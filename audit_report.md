# Audyt techniczny projektu `GhostSocket-Windows`

Przeanalizowałem aktualny stan repozytorium `D:\Projekty\GhostSocket-Windows` (po rozbudowie plików P0–P6, `release.ps1` i `artifacts/`) pod kątem:
1. **Logiki działania i spójności architektury**
2. **Bezpieczeństwa (Security)**
3. **Współczesnych metod programowania (.NET 9 / C# 13 / WPF)**
4. **Optymalizacji wydajności i zużycia pamięci**

> [!IMPORTANT]
> **Najważniejszy wniosek ogólny:** W projekcie znajduje się już wiele nowych klas i zasobów (`xterm.js`, `FreeRdpSessionHost`, `OpenSshTerminalTransport`, `SftpFileManagerService`, `RdpCertificateStore`, `TerminalLogFilterStream`, `RdpConnectionInfoWindow`, `SecurePasteboard`, `WindowsHelloService`, `Velopack`), ale **większość z nich nie jest jeszcze podpięta do działającej aplikacji** — co więcej, między częścią z nich występują realne konflikty ABI i luki bezpieczeństwa opisane poniżej.

---

## 1. Błędy krytyczne i logika działania (do naprawy natychmiast)

| Priorytet | Lokalizacja | Problem | Proponowana poprawka |
|---|---|---|---|
| **KRYTYCZNY** | [RdpCoreAbi.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Core/RdpCoreAbi.cs#L50-L176) vs [RdpCoreNative.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/RdpCoreNative.cs#L9-L114) vs [RDPCore.h](file:///D:/Projekty/GhostSocket-Windows/native/RDPCore/RDPCore.h) vs [RdpCoreAbiSmokeTests.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Tests/RdpCoreAbiSmokeTests.cs#L10-L46) | **Trzy różne, sprzeczne definicje ABI:** `RdpCoreAbi.cs` definiuje `RdpCoreAbiInfo` (4 pola = 16 B, zwrot `bool`), podczas gdy `RdpCoreNative.cs`, `RDPCore.h` i test mają 3 pola (12 B, zwrot `int32_t`, `0 == OK`). Ponadto `RdpCoreNative.cs:110` szuka eksportu `rdpcore_destroy`, a `RDPCore.h` eksportuje `rdpcore_free`. | Ujednolicić jedną definicję ABI w `GhostSocket.Core/RdpCoreAbi.cs` (usunąć duplikaty z `RdpCoreNative.cs` i testów), uzgodnić `rdpcore_get_abi_info` (sygnatura i `structSize`) oraz zmienić `rdpcore_destroy` → `rdpcore_free`. |
| **KRYTYCZNY** | [MainWindow.xaml.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L1813-L1820) | **Błąd logiczny w `ExitMultiExec()`:** linia 1813 czyści `_multiExecBindings.Clear()`, a dopiero linia 1817 wylicza `restoredViews = _multiExecBindings.Select(...)`. Lista jest **zawsze pusta**, więc `ResetAfterMultiExec()` i `RestoreTerminalsAfterMultiExec()` nigdy nie działają. | Zbierać `restoredViews` **przed** wywołaniem `_multiExecBindings.Clear()`. |
| **WYSOKI** | [MainWindow.xaml.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L2197-L2203) | **Martwa funkcja nagrywania sesji:** `SessionLogToggle_Click` przełącza tylko bool `_sessionLogActive` i tekst na pasku stanu — nigdy nie wywołuje `StartSessionLog()` / `StopSessionLog()`, a `SessionLogOption_Click` jest puste (`{ }`). | Podpiąć aktywną kartę `TerminalSessionView` (oraz zapamiętane opcje timestamps/maskowanie) do `TerminalLogFilterStream`. |
| **WYSOKI** | [NodeEditorWindow.xaml.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/NodeEditorWindow.xaml.cs#L618-L651) | **Niezgodne nazwy atrybutów XML z `MRNGNode` i macOS:** edytor zapisuje `OOBConsoleMode`, `OOBCredentialId`, `OOBUsername`, `OOBPassword`, `AuthenticationLevel`, podczas gdy [MRNGNode.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Core/MRNGNode.cs#L18-L22) i `MRemoteNGExporter` używają `NXTOOBEnabled`, `NXTOOBCredentialId`, `NXTOOBUsername`, `NXTOOBPassword`, `RDPAuthenticationLevel`. | Ujednolicić nazwy atrybutów do stałych z `MRNGNode` (`MRNGNode.OobEnabledAttribute` itd.) i dodać migrację odczytu starych kluczy, jeśli istnieją w plikach użytkownika. |
| **WYSOKI** | [NodeEditorWindow.xaml.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/NodeEditorWindow.xaml.cs#L604-L641) | **Ryzyko cichej utraty haseł:** `MRNGCrypto.Encrypt(...) ?? ""` — jeśli szyfrowanie zwróci `null`, istniejące hasło zostaje bez błędu nadpisane pustym ciągiem. | W przypadku `null` przerwać zapis, pokazać błąd użytkownikowi i nie nadpisywać atrybutu. |
| **WYSOKI** | [NodeEditorWindow.xaml.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/NodeEditorWindow.xaml.cs#L531-L537) | **Mutacja modelu przed zapisem:** przełączanie `InheritIconCheck` bezpośrednio modyfikuje `_node.Attributes["InheritIcon"]` jeszcze przed kliknięciem Zapisz — `Anuluj` nie cofa tej zmiany. | Wykonywać podgląd na kopii/zmiennej lokalnej lub dodać pełny snapshot i rollback przy `Cancel`. |
| **ŚREDNI** | **Nieużywane nowe moduły:** [FreeRdpSessionHost.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/FreeRdpSessionHost.cs), [OpenSshTerminalTransport.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/OpenSshTerminalTransport.cs), [SftpFileManagerService.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/SftpFileManagerService.cs), [SecurePasteboard.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/SecurePasteboard.cs), [WindowsHelloService.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/WindowsHelloService.cs), [RdpCertificateStore.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Core/RdpCertificateStore.cs), [TerminalLogFilterStream.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Core/TerminalLogFilterStream.cs), [Assets/xterm/index.html](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Assets/xterm/index.html) | Pliki są w projekcie, ale nie są podłączone do `MainWindow`, `TerminalSessionView` (nadal `RichTextBox`!), `EmbeddedRdpHost` (nadal `mstscax.dll`!) ani `VaultWindow`. `FreeRdpSessionHost` jest wciąż szkieletem bez wywołania `rdpcore_create`. | Podpiąć kolejno zgodnie z planem P1–P4; nie zostawiać w `App` równoległych nieużywanych klas o podobnych nazwach. |
| **ŚREDNI** | [SftpFileManagerService.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/SftpFileManagerService.cs#L38-L74) | Brak obsługi **Jump Hostów** oraz przekazywanie hasła logowania `_password` jako **passphrase klucza prywatnego** (`new PrivateKeyFile(_privateKeyPath, _password)`). Przy niezaszyfrowanym kluczu i haśle fallbackowym uwierzytelnianie może zawieść. | Dodać osobne pole `privateKeyPassphrase`, fallback bez passphrase przy `SshPassPhraseNullOrEmptyException`, obsługę `JumpHops` (wspólny helper z `SshSessionClient`) i czytelny błąd przy pustej liście `authMethods`. |
| **ŚREDNI** | [StringsFileLoader.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/StringsFileLoader.cs#L24-L29) | `GetLanguageCode` obsługuje tylko `pl`, `fr`, reszta spada do `en` (`pt-BR`, `ro`, `tr` nie są mapowane, a w `MainWindow` wciąż są `de`/`es`). Dodatkowo `BlockCommentRegex` potrafi wyciąć `/* ... */` wewnątrz cudzysłowów, a komentarze `//` nie są usuwane. | Ujednolicić enum `AppLanguage` ze wszystkimi 6 plikami `.strings` i zastąpić regex jednoprzebiegowym parserem `ReadOnlySpan<char>`. |
| **ŚREDNI** | [MainWindow.xaml.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L2040-L2115) | W `ConnectionStatusBar` brakuje wiersza hasła (z przełącznikiem jawnego tekstu sterowanym przez `ShowPasswordInClearInStatusBar` i kopiowaniem przez `SecurePasteboard`), a przycisk Kopiuj używa zwykłego `Clipboard.SetText`. | Dodać obsługę hasła (domyślnie zamaskowane) i kopiowanie sekretów przez `SecurePasteboard.CopySecret(...)`. |

---

## 2. Bezpieczeństwo (Security)

1. **Wstrzyknięcie poleceń `cmd.exe` w `MainWindow.xaml.cs` (WYSOKI):**
   - [LaunchConfiguredExternalTool](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L301-L323): `Arguments = $"/c start \"\" cmd /k {expanded}"` — znaki `&`, `|`, `^`, `%VAR%` w polach `Hostname`/`Name` mogą wykonać dowolne polecenie powłoki.
   - [LaunchSftpForNode](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L482-L515) oraz [LaunchExternalCli](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L517-L536): brak walidacji `SSHArgumentValidator` i bezpośrednie składanie `/k sftp -P {port} {userPrefix}{node.Hostname}`.
   - [SessionLogReveal_Click](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L2205-L2209): interpolacja ścieżki do argumentów `explorer.exe`.
   - **Poprawka:** walidować host/user/port przez `SSHArgumentValidator`, używać `ProcessStartInfo.ArgumentList` zamiast ręcznego sklejania `Arguments`, a narzędzia zewnętrzne uruchamiać w zintegrowanej karcie terminala lub przez bezpieczny launcher bez podwójnego `cmd /c start "" cmd /k`.

2. **Wstrzyknięcie opcji SSH w [OpenSshTerminalTransport.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/OpenSshTerminalTransport.cs#L116-L130) (WYSOKI):**
   - Brak wywołania `SSHArgumentValidator.ValidateTarget(...)` i brak separatora `--` przed `target` (np. host zaczynający się od `-oProxyCommand=...`).
   - Używa `-J` zamiast zagnieżdżonego `ProxyCommand` z izolowanym `UserKnownHostsFile`, więc bastiony korzystają z globalnego `~/.ssh/known_hosts`.
   - `StrictHostKeyChecking=ask` przy przekierowanym `stdin` (bez PTY/`SSH_ASKPASS`) na Windows nie pozwala użytkownikowi interaktywnie odpowiedzieć — sesja wisi lub się zrywa.
   - **Poprawka:** wywoływać `TerminalCommandBuilder.SshCommand/SftpCommand` + `SSHArgumentValidator.ValidateTarget` (z `--`), a interaktywne potwierdzanie klucza/hasła obsłużyć przez `SSH_ASKPASS` lub dedykowany transport PTY.

3. **Pozorna ochrona integralności w [RdpCertificateStore.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Core/RdpCertificateStore.cs#L223-L256) i [SshKnownHostsStore.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Core/SshKnownHostsStore.cs#L254-L295) (ŚREDNI/WYSOKI):**
   - Zwykły niekluczowany `SHA256(protectedBytes)` nie chroni przed podmianą pliku (atakujący może podmienić blob i przeliczyć SHA-256).
   - **Poprawka:** użyć `HMAC-SHA256` z kluczem chronionym DPAPI (lub `AesGcm` z kluczem chronionym DPAPI), dodać `optionalEntropy` w `RdpCertificateStore` i `VaultStore` (nie `null`).
   - **Bug fail-closed:** gdy `LastLoadError != null`, kolejne wywołanie `TrustNew()` / `ReplaceTrusted()` **nadpisuje** uszkodzony plik nową pustą bazą z 1 wpisem, niszcząc historię! Należy zablokować zapis przy `LastLoadError != null` (do czasu jawnego potwierdzenia resetu lub naprawy przez użytkownika).
   - **Bug IPv6:** `RdpCertificateRecord.FormatEndpointKey("::1", 3389)` zwraca `"::1:3389"` bez nawiasów kwadratowych — powinno być `"[::1]:3389"` (jak w `SshKnownHostRecord`).

4. **Luki w maskowaniu logów terminala (ŚREDNI/WYSOKI):**
   - [TerminalSessionView.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/TerminalSessionView.cs#L601-L613) w ogóle **nie używa** `TerminalLogFilterStream`, tylko naiwnego `line.Contains("password")`.
   - Sam [TerminalLogFilterStream.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Core/TerminalLogFilterStream.cs#L60-L120) ma 4 istotne problemy:
     1. **Błąd UTF-8:** `_encoding.GetString(buffer, offset, count)` psuje wielobajtowe znaki (np. polskie `ą/ć/ę/ł/ń/ó/ś/ź/ż`) przecięte między paczkami TCP — należy użyć `System.Text.Decoder`.
     2. **Obejście przez sekwencje ANSI i `\r`:** prompt `\x1b[32mPassword\x1b[0m: ` nie dopasowuje `PasswordPromptRegex`.
     3. **Brak limitu bufora linii (`_lineBuffer`):** strumień bez `\n` (np. dane binarne / duży dump) może doprowadzić do `OutOfMemoryException`.
     4. **Rozszerzyć wzorce:** `Authorization: Bearer ...`, `Basic ...`, bloki `-----BEGIN ... PRIVATE KEY-----`.

5. **Niebezpieczny `OpenUrl` w [GitHubUpdateChecker.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/GitHubUpdateChecker.cs#L99-L106) (ŚREDNI):**
   - `Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })` nie sprawdza schematu URL — należy dopuszczać wyłącznie `Uri.UriSchemeHttps` (ochrona przed `file://`, `ms-msdt:` itp.).

6. **Pozorne uwierzytelnianie Windows Hello w [WindowsHelloService.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/WindowsHelloService.cs#L26-L87) (ŚREDNI):**
   - `UserConsentVerifier.RequestVerificationAsync` zwraca tylko status tak/nie — samo wywołanie przed `VaultStore.Unlock()` nie wiąże klucza kryptograficznie z TPM (w przeciwieństwie do `KeyCredentialManager`).
   - Używa `dynamic` na WinRT `IAsyncOperation` bez referencji `Microsoft.Windows.SDK.NET.Ref` — w .NET 9 bez projekcji WinRT nie będzie działać niezawodnie i psuje trimming/AOT.

7. **Bezpieczeństwo [VaultStore.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Core/VaultStore.cs#L247-L290) (ŚREDNI):**
   - Zapis nie jest atomowy (`File.WriteAllBytes` bezpośrednio do `vault.dat` zamiast `.tmp` + `File.Move(..., overwrite: true)`).
   - `ReloadMetadata()` po cichu zamienia błąd odczytu/uszkodzenia w `IsLocked = true` bez `LastLoadError` (ryzyko utraty sejfu).
   - `IsWindowsHelloEnabled` nie jest zapisywane w `VaultEnvelope` (resetuje się po restarcie).
   - Brak auto-locka (15 min / uśpienie `SystemEvents.PowerModeChanged`) oraz zerowania tymczasowej tablicy `plainJson` po `EncryptPayload`.

8. **Przedwczesne `NativeLibrary.Free` w [RdpCoreNative.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/Services/RdpCoreNative.cs#L136-L140) (WYSOKI):**
   - Jeśli jedna sesja wywoła `Dispose()` i zwolni `_moduleHandle`, podczas gdy inna sesja lub `RdpCoreSafeHandle` (finalizer!) jeszcze korzysta z DLL, nastąpi **twardy crash całego procesu WPF (Access Violation)**.
   - **Poprawka:** buforować uchwyt modułu z ref-countingiem (lub ładować raz na czas życia procesu) i zawsze zapewniać, że instancje `RdpCoreSafeHandle` zwalniają się przez `rdpcore_free` **zanim** uchwyt DLL zostanie zwolniony.

9. **Ścieżka certyfikatów i `LastSeenUtc`:**
   - [RdpCertificateStore.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Core/RdpCertificateStore.cs#L193-L199) i `CheckCertificate` zwracają **żywe referencje** do obiektów wewnątrz `_records` bez klonowania (ryzyko wyścigów wątków poza `lock`).

---

## 3. Współczesne praktyki programowania (.NET 9 / C# 13 / WPF)

1. **Refleksja w miejscu zwykłych wywołań:**
   - [AppSettingsWindow.xaml.cs:432](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/AppSettingsWindow.xaml.cs#L432) i [MainWindow.xaml.cs:37](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L37) wywołują statyczną metodę `L10n.SetLanguage(...)` przez `typeof(L10n).GetMethods(...)`!
   - [MainWindow.xaml.cs:991/1000](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/MainWindow.xaml.cs#L991) wywołuje `SendCtrlAltDel` / `ShowConnectionInfo` przez `GetMethod(...)` zamiast interfejsu `IRdpSessionHost`.
   - [EmbeddedRdpHost.cs](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.App/EmbeddedRdpHost.cs#L337-L356) używa `InvokeMember` z pustym `catch { }` (do czasu wyłączenia ActiveX warto przynajmniej logować błędy diagnostyczne).
2. **Duplikacja klas i brak jednego źródła prawdy:**
   - Dwie klasy `NativeLibraryDiagnostics` (w `GhostSocket.Core/RdpCoreAbi.cs` oraz `GhostSocket.App/Services/NativeLibraryDiagnostics.cs`).
   - Dwie różne struktury `RdpCoreAbiInfo` (w `Core`, `App`, `Tests`).
   - **Poprawka:** trzymać wszystkie kontrakty ABI i walidację w `GhostSocket.Core`; testy `GhostSocket.Tests` mają referencjonować dokładnie tę samą strukturę produkcyjną!
3. **Brak `IAsyncDisposable` i `async/await` w `ITerminalTransport`:**
   - Obecny `ITerminalTransport` nadal jest synchroniczny (`SendText(string)`, `SendRaw(byte[])`, `Resize`, `IDisposable`) — nie zgodny z docelowym projektem `IAsyncDisposable` + `ReadOnlyMemory<byte>` + `TerminalOptions` + `TerminalConnectionState` + `ErrorOccurred`.
4. **Wyciszanie wyjątków (`catch { }`):**
   - W projekcie występuje ponad 15 pustych bloków `catch { }` (`EmbeddedRdpHost`, `TerminalSessionView.SendRawText`, `SshAndTelnetClients`, `GitHubUpdateChecker`, `SshKnownHostsStore.TryPersistUnlocked`). Warto wprowadzić prosty lekki logger (`ILogger` / `DiagnosticLog`) zamiast ukrywać błędy.
5. **Prawidłowe `WriteAsync` w `TerminalLogFilterStream.cs`:**
   - Obecnie `WriteAsync` wywołuje synchroniczne `_inner.Write(...)` i zwraca `Task.CompletedTask`. Należy użyć prawdziwego `await _inner.WriteAsync(...)` i dodać override `Write(ReadOnlySpan<byte>)` / `WriteAsync(ReadOnlyMemory<byte>)`.
6. **Testy zależne od ścieżki `bin/Debug`:**
   - [RdpCoreAbiSmokeTests.cs:24-26](file:///D:/Projekty/GhostSocket-Windows/GhostSocket.Tests/RdpCoreAbiSmokeTests.cs#L24-L26) ma wpisane na sztywno `bin\Debug\net9.0-windows` — test nie zadziała dla `Release` ani na serwerze CI.
7. **Brudny kod / dead code:**
   - `NodeEditorWindow.xaml.cs:80`: `if (false) { }`.
   - `MainWindow.xaml.cs`: 2235 linii w jednym pliku code-behind (warto wydzielić `MultiExecCoordinator`, `SessionManager`, `ConnectionTreeController`, `ExternalToolLauncher`).
   - `CheckForUpdates_Click`: `async void` — warto opakować całość w `try/catch`, żeby wyjątek z sieci/UI nie wyłączył aplikacji.
   - `MainWindow.xaml.cs:2155`: `iconGrid.Children[1]` — magiczny indeks zamiast nazwanego pola/ViewModelu.
   - `VaultStore.cs`: `Encoding.UTF8.GetBytes` i tymczasowy bufor `plainJson` nie są zerowane po zapisie (`CryptographicOperations.ZeroMemory`).

---

## 4. Optymalizacje wydajności i pamięci

1. **Usunięcie `RichTextBox` z `TerminalSessionView` (NAJWIĘKSZY zysk):**
   - `RichTextBox` z `FlowDocument` ma narzut `O(n)` przy `TrimBufferIfNeeded()` i przebudowie `Inlines` oraz usuwa/zaznacza węzły na wątku UI co 33 ms. Migracja na **`WebView2 + xterm.js`** (który już jest w `Assets/xterm/`!) drastycznie poprawi FPS, scrollback (10k–100k linii), zużycie pamięci i doda obsługę WebGL + pełne ANSI/TUI.
   - Nawet przed migracją: w obecnym `TerminalSessionView.cs` zamiana `AnsiEscapeRegex` na **`[GeneratedRegex(...)]`** (zero JIT kompilacji przy starcie) i nieczyszczenie `inlines.LastInline` znak po znaku w pętli `while`.
2. **Zapis `LastSeenUtc` w `SshKnownHostsStore` i `RdpCertificateStore`:**
   - Obecnie każde udane połączenie wywołuje pełną serializację JSON + DPAPI + `File.Move` na dysk tylko po to, by zaktualizować `LastSeenUtc`. Warto aktualizować `LastSeenUtc` w pamięci i zapisywać maksymalnie raz na np. 10 min / przy zmianie zaufania / przy zamykaniu aplikacji.
3. **`[GeneratedRegex]` i jednoprzebiegowy parser w `GhostSocket.Core`:**
   - `TerminalLogFilterStream`, `StringsFileLoader` i `NetworkSyntaxHighlighter` używają `RegexOptions.Compiled` (koszt czasu startu i pamięci). W .NET 9 lepiej użyć source-generowanego `[GeneratedRegex]` (zero refleksji i szybszy cold start).
   - W `StringsFileLoader.ParseContent` zastąpienie 2 regexów jednoprzebiegowym skanerem `ReadOnlySpan<char>` usunie zbędne alokacje pośredniego stringa.
4. **Częste alokacje pędzli WPF (`new SolidColorBrush(...)`) w `MainWindow.xaml.cs` i `MultiExecPickerWindow.cs`:**
   - `RefreshConnectionStatusBar()`, `BuildMultiExecGridLayout()`, `BuildLayoutIcon()` tworzą nowe nie-zamrożone obiekty `SolidColorBrush` przy każdym odświeżeniu/kliknięciu. Trzeba przenieść je do zamrożonych stałych (`static readonly SolidColorBrush` z `.Freeze()`) lub zasobów XAML (`App.xaml`).
5. **`MultiExecPickerWindow.UpdateUi()`:**
   - Przy każdej zmianie pojedynczego slotu czyści i odbudowuje od zera wszystkie `ComboBox`y i przyciski układów wraz z ikonami wektorowymi. Lepiej aktualizować `ItemsSource` / właściwości `IsEnabled` / styl aktywnego przycisku.
6. **Zerowanie i `ArrayPool<byte>` w `MRNGCrypto.cs`:**
   - W `MRNGCrypto.Encrypt/Decrypt` (BouncyCastle jest tu uzasadniony, bo mRemoteNG używa 16-bajtowego nonce'a, którego wbudowany `System.Security.Cryptography.AesGcm` nie przyjmuje) warto zerować bufor `plaintext` (`CryptographicOperations.ZeroMemory`) i `pwBytes`, a przy dużych plikach (`FullFileEncryption`) korzystać z `ArrayPool<byte>` zamiast wielokrotnych alokacji.
7. **`SftpFileManagerService`:**
   - Zamiast blokować wątki puli `ThreadPool` przez `Task.Run(() => _client!.UploadFile(...))`, przy wielu równoległych transferach wprowadzić `SemaphoreSlim` (np. limit 2–3 jednoczesnych transferów) i deduplikację sesji/połączeń `SftpClient`, aby nie otwierać osobnego handshake'u SSH dla każdej operacji.
8. **`NodeIcons.cs`:**
   - Ikony są świetnie keszowane i `Freeze()`owane! Jedna drobna poprawka: `CreateBrush(hex)` za każdym razem tworzy `new BrushConverter()` — lepiej użyć `ColorConverter.ConvertFromString` albo jednorazowego statycznego konwertera / `Color.FromRgb`.
9. **Czyszczenie artefaktów z repozytorium:**
   - W `D:\Projekty\GhostSocket-Windows` znajdują się wygenerowane `artifacts/` (~170 MB ZIP-ów + publish) oraz pliki `.bak` (`RDPCore.c.bak`, `RDPCore.h.bak`). Warto upewnić się, że `.gitignore` je wyklucza i nie trafiają do repozytorium.

---

## 5. Rekomendowana kolejność poprawek (szybkie wygrane → architektura)

1. **Krok 1 (Bezpieczeństwo i ABI — najwyższy priorytet):**
   - Ujednolicić `RdpCoreAbiInfo` / `rdpcore_free` / `RDPCore.h` / `RdpCoreNative.cs` / `RdpCoreAbiSmokeTests.cs` (usunąć duplikaty `NativeLibraryDiagnostics`).
   - Naprawić `ExitMultiExec()` (kopia `restoredViews` przed `.Clear()`).
   - Usunąć luki `cmd.exe` / option injection (`LaunchConfiguredExternalTool`, `LaunchSftpForNode`, `OpenSshTerminalTransport`).
   - Naprawić `NodeEditorWindow` (nazwy atrybutów `NXTOOB*`/`RDPAuthenticationLevel`, błąd `Encrypt == null`, rollback `InheritIcon`).
   - Naprawić `RdpCertificateStore` i `SshKnownHostsStore` (IPv6, HMAC-SHA256, fail-closed blokada nadpisania przy `LastLoadError`, klonowanie rekordów, ograniczenie zapisów `LastSeenUtc`).
   - Naprawić `TerminalLogFilterStream` (UTF-8 `Decoder`, ANSI/CR strip, limit bufora, async `WriteAsync`) i podpiąć go do `TerminalSessionView` + `SessionLogToggle_Click`.
2. **Krok 2 (Czystość kodu i wydajność):**
   - Usunąć refleksję (`L10n.SetLanguage`, `SendCtrlAltDel`, `ShowConnectionInfo`), zamrozić `SolidColorBrush`e, dodać `[GeneratedRegex]`, naprawić `StringsFileLoader`, zabezpieczyć `OpenUrl` (`https://`), naprawić atomowy zapis i auto-lock w `VaultStore`.
   - Naprawić `SftpFileManagerService` (oddzielny `privateKeyPassphrase`, jump hosts).
   - Rozbić `MainWindow.xaml.cs` na mniejsze serwisy/kontrolery.
3. **Krok 3 (Integracja gotowych komponentów):**
   - Podpiąć `Assets/xterm/` do `TerminalSessionView` nad nowym asynchronicznym `ITerminalTransport : IAsyncDisposable`.
   - Dokończyć `FreeRdpSessionHost` (BGRA32, TOFU, Connection Info, kursor WPF, natywny `CLIPRDR`).
   - Podpiąć `UpdateManager` z `Velopack` zamiast `GitHubUpdateChecker`.

> **Uwaga o kompilacji:** podczas tego audytu `dotnet build --no-restore -v quiet` zwróciło kod wyjścia `1` bez komunikatu o błędach kompilacji (prawdopodobnie wymagany jest `dotnet restore` lub odświeżenie cache/środowiska po aktualizacji `GhostSocket.App.csproj` z `Velopack`). Po zatwierdzeniu zakresu poprawek sprawdzę pełny log `dotnet build` / `dotnet test` jako pierwszy krok wdrożenia.
