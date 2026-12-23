# Ostateczny plan rozbudowy GhostSocket-Windows (v3: P0–P7)

Zatwierdzone założenia dla `D:\Projekty\GhostSocket-Windows` w oparciu o referencję macOS `D:\Projekty\GhostSocket` (`v2.2.1`, build `2113`):

| Obszar | Ostateczna decyzja |
|---|---|
| **Framework UI** | **WPF (.NET 9 + WPF-UI)** — bez migracji na Avalonię |
| **Terminal** | **WebView2 + xterm.js** oddzielony od transportu przez uniwersalny **`ITerminalTransport : IAsyncDisposable`** |
| **SSH** | **`SSH.NET` jako domyślny backend** + opcjonalny systemowy **`OpenSSH`** (bez wymuszania `ConPTY` we wspólnej architekturze) |
| **SFTP** | **3 tryby:** (1) `SFTP Terminal`, (2) natywny dwupanelowy **`SFTP File Manager`**, (3) opcjonalny **`WinSCP`** |
| **RDP** | **FreeRDP 3 (`RDPCore.dll`)** jako docelowy silnik z **`mstscax.dll` jako tymczasowym fallbackiem**; wersjonowane ABI, diagnostyka natywna, TOFU z historią, telemetria, kursor WPF, natywny Windows `CLIPRDR` |
| **Aktualizacje** | **Velopack** (źródło: GitHub Releases) |

---

## 1. Kluczowe ustalenia architektoniczne (obowiązujące od P0)

### A. Uniwersalny `ITerminalTransport : IAsyncDisposable`
Całkowicie oddziela komunikację od emulatora VT (`xterm.js` nie wie, czy gada z `SSH.NET`, `OpenSSH` czy `Telnet`). Obsługuje strumienie **binarne** (`ReadOnlyMemory<byte>`), kodowanie, stan połączenia, błędy transportowe, resize i czyste zamykanie:

```csharp
public enum TerminalConnectionState { Disconnected, Connecting, Connected, Disconnecting, Faulted }

public sealed class TerminalOptions
{
    public required string Host { get; init; }
    public int Port { get; init; }
    public string Username { get; init; } = "";
    public string Password { get; init; } = "";
    public string? PrivateKeyPath { get; init; }
    public IReadOnlyList<ConnectionHop> JumpHops { get; init; } = [];
    public Encoding Encoding { get; init; } = Encoding.UTF8;
    public int InitialColumns { get; init; } = 120;
    public int InitialRows { get; init; } = 36;
}

public sealed class TerminalDataEventArgs : EventArgs
{
    public required ReadOnlyMemory<byte> Data { get; init; }
    public bool IsErrorStream { get; init; }
}

public interface ITerminalTransport : IAsyncDisposable
{
    TerminalConnectionState State { get; }
    bool IsConnected { get; }
    Encoding Encoding { get; }

    Task ConnectAsync(TerminalOptions options, CancellationToken ct);
    Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct);
    Task ResizeAsync(int columns, int rows, CancellationToken ct);
    Task DisconnectAsync(CancellationToken ct);

    event EventHandler<TerminalDataEventArgs>? DataReceived;
    event EventHandler<TerminalConnectionState>? StateChanged;
    event EventHandler<Exception>? ErrorOccurred;
}
```

### B. Wersjonowane ABI i diagnostyka natywna `RDPCore.dll`
Wszystkie struktury przekazywane przez P/Invoke między `RDPCore.c` a C# otrzymują:
- jawne pola `uint32_t structSize;` oraz `uint32_t abiVersion;` (`RDPCORE_ABI_VERSION`),
- stałe typy o jawnych rozmiarach (`uint32_t`, `uint64_t`, `int32_t`, stałe tablice `char[...]`) i jednoznaczne wyrównanie (`#pragma pack` / `StructLayout(LayoutKind.Sequential, Pack = 8)`),
- **testy zgodności ABI C ↔ C#** (np. `rdpcore_get_abi_info()` zwracające `abiVersion` oraz `sizeof(RDPCoreStats)` w porównaniu z `Marshal.SizeOf<RdpCoreStats>()`),
- **kontrakt własności buforów i wątków:** wszystkie bufory callbacków są ważne wyłącznie podczas wywołania (C# kopiuje synchronicznie); żaden callback FreeRDP nie dotyka bezpośrednio kontrolek WPF (marszaling przez `Dispatcher` / kolejki ramek),
- **moduł diagnostyki natywnej `NativeLibraryDiagnostics`:** weryfikacja obecności `RDPCore.dll`, `freerdp3.dll`, `winpr3.dll`, `libcrypto-3-x64.dll`, `libssl-3-x64.dll`, `legacy.dll`, logowanie błędów `NativeLibrary.TryLoad` / `Win32Exception`, sprawdzenie `abiVersion`, diagnostyka callbacków i bezpieczne zwalnianie uchwytów natywnych (`SafeHandle` / blokada wielokrotnego `free`).

### C. Natywny Windows `CLIPRDR` (bez `text/uri-list` jako formatu docelowego)
Dla Windows wdrażamy standardowe formaty schowka systemowego:
- **Windows → RDP:**
  1. Pobranie listy plików z `CF_HDROP`.
  2. Walidacja ścieżek i polityki transferu (`GhostSocketDirectTransferPolicy`: 50 MiB/plik, 10 plików, 500 MiB kolejka, odrzucanie symlinków/reparse points, TOCTOU).
  3. Udostępnienie plików przez `FileGroupDescriptorW` (`CFSTR_FILEDESCRIPTORW`).
  4. Obsługa żądań `FileContents` (`CFSTR_FILECONTENTS`) na żądanie serwera.
- **RDP → Windows:**
  1. Odbiór `FileGroupDescriptorW` (`onClipboardRemoteFiles` + blokada `clipDataId` + sanityzacja ścieżek względnych).
  2. Udostępnienie natywnego obiektu OLE **`IDataObject`** (`CFSTR_FILEDESCRIPTORW` + `CFSTR_FILECONTENTS`).
  3. Strumieniowanie zawartości przez **`IStream`** (paczki 512 KiB, opóźnione pobieranie przy `Ctrl+V` w Eksploratorze).
  4. Kontrola transferu (`TransferWindow`), zarządzanie katalogami tymczasowymi i bezpieczne sprzątanie zasobów.

*(Uwaga: `RDPCore.c` posiada obecnie `rdpcore_clipboard_provide_files(uriList)` oparte o `text/uri-list` — w P4 dodamy natywne API po stronie `RDPCore.c` przyjmujące deskryptory `RDPCoreLocalFile` i obsługujące `FileGroupDescriptorW`/`FileContents` bezpośrednio bez pośrednictwa `text/uri-list`.)*

### D. TOFU z historią certyfikatów i kontrolą integralności
Rozróżniamy **5 jawnych stanów** certyfikatu RDP (`host:port`):
1. `FirstSeen` — pierwsze połączenie: dialog ze szczegółami (CN, Subject, Issuer, SHA-256) i pytaniem o akceptację.
2. `Matched` — zgodny z zapisanym fingerprintem: połączenie przepuszczane automatycznie.
3. `Changed` — **zmieniony fingerprint**: wyraźne ostrzeżenie i **twarda blokada**; stary wpis **nie jest nadpisywany automatycznie** (użytkownik może odrzucić albo jawnie zastąpić zaufany wpis — historia zmian jest zachowywana).
4. `TrustedByCA` — poprawnie zweryfikowany przez systemowy CA Windows.
5. `Rejected` — odrzucony (lub tryb `AuthRequired` bez zaufania CA).

Lokalny magazyn chroniony jest przez **DPAPI (`CurrentUser`) + weryfikację integralności (HMAC-SHA256 / AES-GCM z jawną obsługą błędów uszkodzenia pliku — fail-closed, nigdy ciche resetowanie)**.

### E. Bezpieczeństwo nagrywania terminala (maskowanie przed zapisem)
Dedykowany potok **`TerminalLogFilterStream`**:
- dane przechodzą przez filtr maskujący **zanim** trafią na dysk (żaden niefiltrowany bufor nie jest zapisywany),
- redakcja jawnych wzorców (`password=`, `passwd=`, `secret=`, `token=`, `api_key=`, `apikey=`, `passphrase=`) oraz linii bezpośrednio po rozpoznanych promptach hasła,
- jawna informacja w UI, że maskowanie jest heurystyczne (niestandardowe prompty urządzeń mogą wymagać uwagi użytkownika).

---

## 2. Wykryte błędy do natychmiastowego usunięcia (oraz czego nie kopiujemy z macOS)

### Błędy w `GhostSocket-Windows`
1. [MainWindow.xaml](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml#L71) — `<ui:Button>` zagnieżdżone wewnątrz `<MenuItem x:Name="MenuTools">`.
2. [SshAndTelnetClients.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/SshAndTelnetClients.cs#L70) — **krytyczne (MITM):** bezwarunkowe `e.CanTrust = true` na `HostKeyReceived`.
3. [SshAndTelnetClients.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/SshAndTelnetClients.cs#L66-L81) — odwrócona kolejność łańcucha Jump Host (łączy się z celem przed bastionem).
4. [RDPCore.h](file:///D:/Projekty/GhostSocket-Windows/native/RDPCore/RDPCore.h#L106) / [RDPCore.c](file:///D:/Projekty/GhostSocket-Windows/native/RDPCore/RDPCore.c#L1037) — brak `RDPCORE_API` przed `rdpcore_create`.
5. [MainWindow.xaml.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L292-L313) — naiwny `string.Replace` z jawnym `%Password%` zamiast `MacroExpander`.
6. [AppSettings.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/AppSettings.cs) — 20+ niepodpiętych ustawień.
7. [Localization.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Localization.cs) — nie ładuje 6 gotowych plików `.strings` (`en`, `pl`, `fr`, `pt-BR`, `ro`, `tr`).

### Błędy z wersji macOS (pomijamy)
- Brak `case .http:` w `SessionTabViews.swift` (na Windows `WebView2` już działa i będzie rozbudowany).
- Niepoprawne `.disabled(model?.dirty != true)` przy „Find in Terminal…” w `MRemoteApp.swift:179`.
- Twardy clamp `max(100_000, requestedLines)` w `applyScrollbackLines`.
- Nieużywane `Touch ID` (na Windows wdrażamy realne `Windows Hello`).

---

## 3. Plan realizacji krok po kroku (P0 → P7)

### P0 — Naprawa błędów, bezpieczeństwo SSH, fundamenty Core i smoke-test `RDPCore.dll`
1. Naprawić [MainWindow.xaml](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml#L71) (przeniesienie `AppSettingsBtn` i `SplitViewBtn` na `ToolbarDock`).
2. **Bezpieczeństwo SSH (priorytet!):**
   - usunąć bezwarunkowe `e.CanTrust = true` w `SshSessionClient`,
   - utworzyć `SshKnownHostsStore` (izolowany `%APPDATA%\GhostSocket\known_hosts` z porównaniem fingerprintów SHA-256, dialogiem akceptacji pierwszego połączenia i blokadą przy zmianie klucza),
   - naprawić kolejność łańcuchowania Jump Hostów (`hops[0] → hops[1] → ... → target`),
   - dodać obsługę kluczy prywatnych (`NXTSSHKeyPath` / `PrivateKeyFile`).
3. **Diagnostyka i smoke-test `RDPCore.dll` już w P0:**
   - dodać `RDPCORE_API` przed `rdpcore_create` w `RDPCore.h` i `RDPCore.c`,
   - dodać funkcję `rdpcore_get_abi_info(RDPCoreAbiInfo *out)` i wersjonowanie (`structSize`, `abiVersion`),
   - przekompilować `RDPCore.dll` (CMake/vcpkg),
   - napisać `NativeLibraryDiagnostics` i minimalny test w `GhostSocket.Tests` weryfikujący załadowanie DLL, zgodność `abiVersion` i rozmiarów struktur C ↔ C#.
4. Zaktualizować `BackupManager` (respektuje `BackupCopiesToKeep`, w tym `0`).
5. Przenieść brakującą logikę z macOS do `GhostSocket.Core`:
   - `GhostSocketFolderGraphValidator.cs`,
   - `GhostSocketDirectTransferPolicy.cs` (z obsługą Windows reparse points/symlinków i TOCTOU),
   - `MRemoteNGExport.cs` (zgodność z mRemoteNG 2.6, czyszczenie `NXT*`, opcje poświadczeń),
   - `RDPFileParser.cs` (UTF-16LE/BE, UTF-8, CP1252, IPv6, gateway, ignorowanie dysków i `password 51`),
   - `TerminalAutomation.cs` (`SSHArgumentValidator`, `TerminalPromptDetector`, `OobStateMachine`),
   - rozszerzony `MacroExpander.cs` (11 makr, blokada `%Password%`, `SanitizedEnvironment()`),
   - weryfikacja `ConfConsParser`/`ConfConsSerializer` dla schematów **2.6–2.9**, `RDPDiskDrives`, `NXTSSHKeyPath`, `NXTOOB*`, `RepairedDuplicateIDs`.
6. Rozbudować testy jednostkowe w `GhostSocket.Tests` i zweryfikować `dotnet build` + `dotnet test`.

---

### P1 — `ITerminalTransport` + `WebView2 / xterm.js` + `SSH.NET` (+ opcjonalny `OpenSSH`)
1. Wprowadzić uniwersalny interfejs **`ITerminalTransport : IAsyncDisposable`** (binarny, asynchroniczny, `TerminalOptions`, `TerminalDataEventArgs`, `TerminalConnectionState`, `ErrorOccurred`, `Encoding`).
2. Przepisać `SshSessionClient` (`SSH.NET` — **domyślny backend**) i `TelnetSessionClient` na nowy `ITerminalTransport`.
3. Dodać opcjonalny **`OpenSshTerminalTransport`** (`ssh.exe` / `sftp.exe` przełączalny globalnie i per połączenie; `ITerminalTransport` nie wymusza `ConPTY` — PTY jest wyłącznie wewnętrznym detalem implementacji na Windows, zachowując przenośność architektury), z izolowanym `known_hosts`, `SSHArgumentValidator`, zagnieżdżonym `ProxyCommand` i cache `IPQoS=none` (TTL 24h, LRU 50).
4. Zbudować nowy **`TerminalSessionView`** oparty na lokalnie osadzonych zasobach **`WebView2 + xterm.js`** (bez internetu):
   - pełny VT100/xterm-256color, alternate screen (`vim`/`htop`/`less`), WebGL renderer, `fit`, `web-links`,
   - **15 motywów** z `TerminalThemes.swift` (domyślnie `Dracula`),
   - `TerminalFontSize` + `Ctrl+=`/`Ctrl+-`/`Ctrl+0` + `Ctrl+scroll`,
   - `CursorBlink` (`Off`, `Slow`, `Medium`, `Fast`),
   - `TerminalScrollback` (dokładnie wg ustawienia użytkownika),
   - `UpdateTabTitleFromTerminal` (OSC 0/1/2),
   - pasek wyszukiwania **`Ctrl+F`** (`xterm-addon-search`: podświetlenie wszystkich trafień, `index/total`, case-sensitive, prev/next),
   - UX PuTTY-style: copy-on-select (z ochroną schowka), prawoklik (Kopiuj, Wklej z bracketed paste, Kopiuj wszystko, Wyczyść scrollback/ekran/wszystko), Shift-drag, opcja `Alt` jako Meta (domyślnie wyłączona dla polskich znaków).
5. Przenieść pełny **`NetworkSyntaxHighlighter`** (15 reguł, Cisco/Fortinet/Check Point/Palo Alto/Juniper/Linux, theme-aware ANSI 256, cache hashy wierszy, throttling, pomijanie alternate screen).
6. Podpiąć **automatyzację SSH/SFTP i 2-etapowe logowanie OOB** (jednorazowe hasło, wakeup `Enter`, timeout 35s, rozbrojenie po klawiszu).
7. Dodać **`TerminalLogFilterStream`** i nagrywanie logu sesji (Start/Stop, znaczniki czasu, **maskowanie sekretów przed zapisem na dysk**).
8. Przenieść uruchamianie narzędzi zewnętrznych do zintegrowanej karty terminala (z `MacroExpander`, blokadą `%Password%` i wyczyszczonym środowiskiem).

---

### P2 — SFTP: 3 tryby pracy (Terminal + Dwupanelowy File Manager + WinSCP)
1. **`SFTP Terminal`** — interaktywna sesja CLI `sftp` w karcie `xterm.js` (z tym samym jump hostem, kluczami i `known_hosts`).
2. **Natywny dwupanelowy `SFTP File Manager` (oparty o `Renci.SshNet.SftpClient`):**
   - wspólna sesja / jump host chain / `SshKnownHostsStore` / klucze prywatne,
   - dwa panele: **Lokalny** (dyski, katalogi, ścieżka, sortowanie) i **Zdalny** (`SFTP`),
   - operacje: Upload, Download, tworzenie katalogów, zmiana nazwy, usuwanie (z potwierdzeniem), odświeżanie, podgląd uprawnień/rozmiaru/daty, drag-and-drop między panelami,
   - **kolejka transferów** z postępem (pasek, prędkość, ETA, anulowanie, ponowienie, raport błędów) oraz asynchronicznym działaniem bez blokowania UI.
3. **`WinSCP`** — zachowanie opcjonalnego uruchomienia zewnętrznego klienta z menu kontekstowego.

---

### P3 — Podstawowy FreeRDP 3 (`RDPCore.dll`) z fallbackiem `mstscax.dll`
1. Wydzielić wspólny interfejs **`IRdpSessionHost`** (aby użytkownik mógł przełączać między `FreeRDP 3` a tymczasowym fallbackiem `mstscax.dll` globalnie lub per połączenie).
2. Rozszerzyć `RDPCore.h` / `RDPCore.c` o wersjonowane struktury ABI (`structSize`, `abiVersion`, `RDPCoreStatsV1` z `colorDepth`, `codecName`, `connectionState`, `activeChannelsMask`, `inPackets`, `outPackets`) + testy zgodności C ↔ C#.
3. Zaimplementować **`RdpCoreNative.cs`** (P/Invoke + `SafeHandle` + `NativeLibraryDiagnostics`) z gwarancją wątkowości (brak bezpośrednich wywołań WPF z callbacków natywnych).
4. Zaimplementować podstawowy **`FreeRdpSessionHost.cs`**:
   - renderowanie `BGRA32` → `WriteableBitmap` (koalescencja klatek na `Dispatcher`),
   - mysz, scroll, klawiatura (scancodes + Unicode + natywne `Ctrl+Alt+Del`),
   - dynamiczny resize (`DISP` z debounce 300 ms), 17 rozdzielczości, `FitToWindow`, `SmartSize`, `Fullscreen`, DPI `PerMonitorV2`,
   - podstawowy schowek tekstowy i obrazów,
   - auto-reconnect (10×2s), fallback grafiki legacy, logowanie diagnostyczne,
   - bezpieczne zamykanie sesji i zwalnianie uchwytów natywnych (zero wycieków przy zamykaniu kart).

---

### P4 — Zaawansowany FreeRDP 3 (TOFU, Connection Info, Kursor, Natywny `CLIPRDR`, Gateway)
1. **TOFU z historią certyfikatów (`RdpCertificateStore`):**
   - 5 stanów: `FirstSeen`, `Matched`, `Changed`, `TrustedByCA`, `Rejected`,
   - DPAPI + weryfikacja integralności (fail-closed),
   - dialog akceptacji przy 1. połączeniu; przy zmianie fingerprintu ostrzeżenie i **twarda blokada** bez automatycznego nadpisywania starego wpisu (zachowanie historii),
   - aktywna sonda TLS dla przypadków bez wywołania callbacku (tylko połączenia bezpośrednie).
2. **Connection Info (`RdpConnectionInfoWindow`):**
   - odświeżanie co 1s: rozdzielczość, głębia kolorów, kodek (`AVC444v2`/`H.264`/`Progressive`/`RFX`/`Bitmap`), stan połączenia, aktywne kanały wirtualne (`cliprdr`, `disp`, `rdpgfx`, `rdpdr`, `rdpsnd`), RTT (średnie/bazowe), przepustowość, **FPS renderowania**, B/s, pakiety, certyfikat/SHA-256, gateway, KLID, czas sesji, przycisk Kopiuj.
3. **Zdalny kursor WPF:** obsługa `onCursorShape` (BGRA z kanałem alfa/przezroczystością, hotspot `hotX/hotY`, skalowanie DPI `PerMonitorV2`), `onCursorHidden` i `onCursorDefault` (poprawna konwersja na `System.Windows.Input.Cursor` i zwalnianie uchwytów HICON/bitmap).
4. **Dwukierunkowy natywny schowek plików (`CLIPRDR`):**
   - rozszerzenie `RDPCore.c` o natywne API dla Windows `FileGroupDescriptorW` / `FileContents` (bez `text/uri-list` jako formatu docelowego),
   - **Windows → RDP:** `CF_HDROP` → walidacja `GhostSocketDirectTransferPolicy` → `FileGroupDescriptorW` → obsługa żądań `FileContents`,
   - **RDP → Windows:** odbiór `FileGroupDescriptorW` → własny OLE `IDataObject` (`CFSTR_FILEDESCRIPTORW` + `CFSTR_FILECONTENTS`) → strumieniowanie `IStream` (paczki 512 KiB) → katalogi tymczasowe z czyszczeniem → blokada `clipDataId`,
   - okno postępu `TransferWindow` (po 0.7 s, prędkość, ETA, Anuluj).
5. **RD Gateway** (HTTP + RPC, obsługa `onGatewayMessage` z oknem zgody/warunków).
6. **Polityka bezpieczeństwa udostępnionego folderu** (walidacja ścieżki, zgoda per `host|path` pod DPAPI z integralnością).
7. **Mapowanie klawiatur:** KLID + tabela `WindowsLayouts` (CLDR) + opcja `Ctrl+W` i interpolacji obrazu (`Automatic`/`Smooth`/`Sharp`).

---

### P5 — Pozostałe funkcje UI i pełna parzystość z macOS
1. **Lokalizacja z 6 plików `.strings`** (`en`, `pl`, `fr`, `pt-BR`, `ro`, `tr`): loader w `Localization.cs`, uzupełnienie brakujących 62 kluczy + kluczy Windows, usunięcie `Tr(...)` z `AppSettingsWindow`, żywe przełączanie.
2. **Podpięcie wszystkich `AppSettings`** (`UiFontSize`, `RowHeight`, `ShowProtocolTypeInList`, `ShowPasswordInClearInStatusBar`, `CtrlWClosesTab`, `CloseTabOnDisconnectRdp`, auto-save `DispatcherTimer`, `WindowCloseGuard`).
3. **HTTP/HTTPS (`HttpSessionView` nad `WebView2`):** profil ephemeralny (`InPrivate`), pasek nawigacji z kłódką TLS, origin-scoped autofill (Basic/Digest/NTLM + JS DOM dla SPA, bez auto-submit), przypinanie certyfikatów TLS (DPAPI + integralność).
4. **Drzewo połączeń i panele:** linie drzewa mRemoteNG (`+`/`-`), zielona odznaka aktywnej sesji, pamięć rozwinięcia per plik, **Drag & Drop** z linią wstawiania, ulepszone wyszukiwanie (`Panel` + poddrzewo folderu), pasek **`PanelTabBar`** z licznikami.
5. **44 ikony urządzeń/vendorów/protokołów** (spójne z `IconLibrary.swift`).
6. **Rozbudowany `NodeEditorWindow`:** kategorie (`General`/`Connection`/`Credentials`/`Appearance`/`Advanced`), materializacja `Inherit*`, `NXTSSHKeyPath` (walidacja ACL + `icacls`), **OOB Console**, 17 rozdzielczości RDP, wybór backendu SSH (`SSH.NET`/`OpenSSH`) i RDP (`FreeRDP`/`ActiveX`), pamięć rozmiaru okna (`Folder`/`Connection`), rollback `Cancel/Discard`.
7. **MultiExec** (2–4 sesje SSH/Telnet, 9 układów siatki, zamiana slotów, **Broadcast input**), zachowując istniejący 2-panelowy split widok.
8. **Vault i Security:** `SecurePasteboard` (czyszczenie po 30 s), auto-lock (15 min / uśpienie), licznik użycia, okno odblokowania przy łączeniu, **Windows Hello** (`UserConsentVerifier`), nowa zakładka **`Ustawienia → Bezpieczeństwo`** (przegląd/usuwanie certów RDP TOFU + historii, HTTPS, `known_hosts`, udostępnionych folderów).
9. **Ergonomia wielookienna:** `ConnectionStatusBar` (z kopiowaniem jednym kliknięciem), wiele okien (1 plik = 1 okno z deduplikacją), przywracanie otwartych plików i sesji, przeciąganie kolejności kart, pełne menu kontekstowe karty (Reconnect/Duplicate/Rename/Reveal/Connection Info/Copy Password), podgląd na żywo po najechaniu (`0.6 s`), tryb pełnoekranowy (3 tryby).
10. **`.rdp` / `rdp://` i eksport:** import wielu `.rdp`, uruchamianie `.rdp`/`rdp://` jako sesji tymczasowej po oknie poświadczeń, opcjonalna rejestracja w `HKCU`, eksport `Plik → Eksportuj do mRemoteNG XML...`.
11. **Pomoc / About / WhatsNew:** okno Pomocy, ulepszone About, jednorazowe okno Co nowego po aktualizacji.

---

### P6 — Velopack i dystrybucja
1. Integracja **Velopack** (źródło: GitHub Releases) — sprawdzanie aktualizacji w tle i z menu `Pomoc → Sprawdź aktualizacje…`, pobieranie delta, instalacja i restart.
2. Skrypt wydania (`release.ps1` + opcjonalnie GitHub Actions): publikacja `win-x64` (i docelowo `win-arm64`), pakowanie `RDPCore.dll`, `freerdp3.dll`, `winpr3.dll`, `libcrypto`/`libssl`, `legacy.dll`, zasobów `xterm.js` i `.strings`, generowanie pakietu instalatora Velopack.

---

### P7 — Testy końcowe i weryfikacja produkcyjna
1. `dotnet build` + `dotnet test` (core, walidatory, ABI C ↔ C#, parsery, filtr logów, polityka transferu).
2. Checklista E2E: `confCons.xml` (2.6–2.9 + pełne szyfrowanie + mRemoteNG), `.rtsz`, `.rdp`, `SSH.NET` + `OpenSSH` (host keys, jump chain, klucze, logi maskowane, `Ctrl+F`, MultiExec), `SFTP` (Terminal + dwupanelowy File Manager + WinSCP), `FreeRDP 3` (TOFU 5 stanów + blokada zmiany, Connection Info, kursor WPF, natywny `CLIPRDR` w obie strony, Gateway, resize, scancodes, fallback `mstscax.dll`), `WebView2` HTTP/HTTPS (autofill + TLS), Vault + Windows Hello + `SecurePasteboard`, 6 języków, aktualizacja Velopack.
