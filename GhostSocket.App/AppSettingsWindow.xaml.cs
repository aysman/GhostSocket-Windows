using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GhostSocket.App.Services;
using Wpf.Ui.Controls;

namespace GhostSocket.App;

public partial class AppSettingsWindow : FluentWindow
{
    public bool LanguageChanged { get; private set; }
    public bool MasterPasswordChangeRequested { get; private set; }

    private readonly ObservableCollection<ExternalToolEntry> _tools = new();
    private readonly bool _hasCustomMasterPassword;
    private AppLanguage _previewLang;

    public AppSettingsWindow(bool hasCustomMasterPassword = false)
    {
        _hasCustomMasterPassword = hasCustomMasterPassword;
        InitializeComponent();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
                e.Handled = true;
            }
        };

        var s = AppSettingsStore.Current;

        UiFontSlider.Value = s.UiFontSize;
        TermFontSlider.Value = s.TerminalFontSize;
        RowHeightSlider.Value = s.RowHeight;

        SelectComboContent(ThemeCombo, s.TerminalTheme);
        SyntaxHighlightToggle.IsChecked = s.NetworkCliSyntaxHighlighting;
        SelectComboTag(CursorBlinkCombo, s.CursorBlink);
        SelectComboTag(ScrollbackCombo, s.TerminalScrollback.ToString());
        OscTitleToggle.IsChecked = s.UpdateTabTitleFromTerminal;

        RdpKeyPositionsToggle.IsChecked = s.SendKeystrokesAsKeyPositionsRdp;
        SelectComboTag(ScaledRdpCombo, s.ScaledRdpImage);
        CtrlWCloseToggle.IsChecked = s.CtrlWClosesTab;
        ShowProtoListToggle.IsChecked = s.ShowProtocolTypeInList;
        LivePreviewToggle.IsChecked = s.LivePreviewOnTabHover;
        CloseOnDisconnectToggle.IsChecked = s.CloseTabOnDisconnectRdp;
        ReopenConnectionsToggle.IsChecked = s.ReopenLastConnectionsOnLaunch;

        SelectComboTag(AutoSaveCombo, s.SaveChangesAutomatically);
        SelectComboTag(BackupCopiesCombo, s.BackupCopiesToKeep.ToString());
        ReopenConfigsToggle.IsChecked = s.ReopenSameConfigFilesOnLaunch;
        ShowWhatsNewToggle.IsChecked = s.ShowWhatsNewAfterUpdate;
        ShowClearPwdToggle.IsChecked = s.ShowPasswordInClearInStatusBar;

        SetSharedFolderDisplay(s.SharedFolderRdp);
        DiagLoggingRdpToggle.IsChecked = s.DiagnosticLoggingRdp;

        foreach (var t in s.ExternalTools)
            _tools.Add(new ExternalToolEntry { Name = t.Name, Command = t.Command });
        ExternalToolsList.ItemsSource = _tools;

        SelectComboTag(LangCombo, s.InterfaceLanguage);
        _previewLang = ResolveLanguageFromTag(s.InterfaceLanguage);
        ApplySettingsLocalization(_previewLang);
    }

    public static AppLanguage ResolveSystemLanguage()
    {
        string iso = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
        return iso switch
        {
            "pl" => AppLanguage.Polish,
            "de" => AppLanguage.German,
            "fr" => AppLanguage.French,
            "es" => AppLanguage.Spanish,
            _ => AppLanguage.English
        };
    }

    public static AppLanguage ResolveLanguageFromTag(string? tag) => tag switch
    {
        "Polish" => AppLanguage.Polish,
        "English" => AppLanguage.English,
        "German" => AppLanguage.German,
        "French" => AppLanguage.French,
        "Spanish" => AppLanguage.Spanish,
        _ => ResolveSystemLanguage()
    };

    private string Tr(string pl, string en, string de, string fr, string es) => _previewLang switch
    {
        AppLanguage.Polish => pl,
        AppLanguage.German => de,
        AppLanguage.French => fr,
        AppLanguage.Spanish => es,
        _ => en
    };

    private void ApplySettingsLocalization(AppLanguage lang)
    {
        _previewLang = lang;
        if (WindowTitleBar is null) return;

        string winTitle = Tr("GhostSocket — Ustawienia", "GhostSocket — Settings", "GhostSocket — Einstellungen", "GhostSocket — Paramètres", "GhostSocket — Configuración");
        Title = winTitle;
        WindowTitleBar.Title = winTitle;

        TabAppearanceBtn.Content = Tr("Wygląd", "Appearance", "Darstellung", "Apparence", "Apariencia");
        TabExternalBtn.Content = Tr("Narzędzia zewnętrzne", "External tools", "Externe Werkzeuge", "Outils externes", "Herramientas externas");
        TabLanguageBtn.Content = Tr("Język", "Language", "Sprache", "Langue", "Idioma");

        HdrAppearanceTxt.Text = Tr("Wygląd", "Appearance", "Darstellung", "Apparence", "Apariencia");
        HdrLanguageTxt.Text = Tr("Język", "Language", "Sprache", "Langue", "Idioma");

        LblThemeTxt.Text = Tr("Motyw terminala", "Terminal theme", "Terminal-Design", "Thème du terminal", "Tema del terminal");
        LblSyntaxTxt.Text = Tr("Kolorowanie składni CLI sieciowego", "Network CLI syntax highlighting", "Netzwerk-CLI-Syntaxhervorhebung", "Coloration syntaxique CLI réseau", "Resaltado de sintaxis CLI de red");
        DescSyntaxTxt.Text = Tr(
            "Koloruje adresy IP, interfejsy (Cisco, Fortinet, Check Point, Palo Alto), stany UP/DOWN oraz adresy MAC zgodnie z aktywnym motywem terminala.",
            "Colorizes IP addresses, interfaces (Cisco, Fortinet, Check Point, Palo Alto), UP/DOWN states, and MAC addresses using the active terminal theme.",
            "Färbt IP-Adressen, Schnittstellen (Cisco, Fortinet, Check Point, Palo Alto), UP/DOWN-Status und MAC-Adressen im aktiven Terminal-Design ein.",
            "Colore les adresses IP, interfaces (Cisco, Fortinet, Check Point, Palo Alto), états UP/DOWN et adresses MAC selon le thème actif.",
            "Colorea direcciones IP, interfaces (Cisco, Fortinet, Check Point, Palo Alto), estados UP/DOWN y direcciones MAC según el tema activo.");

        LblCursorBlinkTxt.Text = Tr("Miganie kursora", "Cursor blink", "Cursorblinken", "Clignotement du curseur", "Parpadeo del cursor");
        CbCursorOff.Content = Tr("Wyłączone", "Off", "Aus", "Désactivé", "Desactivado");
        CbCursorSlow.Content = Tr("Wolne", "Slow", "Langsam", "Lent", "Lento");
        CbCursorMedium.Content = Tr("Średnie", "Medium", "Mittel", "Moyen", "Medio");
        CbCursorFast.Content = Tr("Szybkie", "Fast", "Schnell", "Rapide", "Rápido");

        LblScrollbackTxt.Text = Tr("Bufor przewijania terminala", "Terminal scrollback", "Terminal-Scrollback", "Historique du terminal", "Historial del terminal");
        DescScrollbackTxt.Text = Tr(
            "Ile linii historii przechowuje terminal. Dotyczy też otwartych kart; większa liczba linii zużywa więcej pamięci.",
            "How much history a terminal keeps. Applies to open tabs too; more lines means more memory.",
            "Wie viel Verlauf ein Terminal speichert. Gilt auch für offene Tabs; mehr Zeilen verbrauchen mehr Speicher.",
            "Nombre de lignes conservées par le terminal. S'applique aux onglets ouverts ; plus de lignes consomme plus de mémoire.",
            "Cuántas líneas de historial conserva el terminal. Se aplica a pestañas abiertas; más líneas usan más memoria.");

        LblOscTitleTxt.Text = Tr("Aktualizuj tytuł karty z terminala (OSC 0/1/2)", "Update tab title from terminal (OSC 0/1/2)", "Tab-Titel aus Terminal aktualisieren (OSC 0/1/2)", "Mettre à jour le titre d'onglet depuis le terminal (OSC 0/1/2)", "Actualizar título de pestaña desde el terminal (OSC 0/1/2)");

        LblRdpKeysTxt.Text = Tr("Wysyłaj naciśnięcia klawiszy jako pozycje klawiatury (RDP)", "Send keystrokes as key positions (RDP)", "Tastendrücke als Tastenpositionen senden (RDP)", "Envoyer les frappes comme positions de touches (RDP)", "Enviar pulsaciones como posiciones de tecla (RDP)");
        DescRdpKeysTxt.Text = Tr(
            "Programy konsolowe czytające surowe wejście klawiatury (np. powershell.exe) wymagają kodów pozycji zamiast znaków. Wyłącz, jeśli sesja wpisuje błędne znaki.",
            "Console programs that read raw keyboard input — powershell.exe among them — receive nothing when keys arrive as characters. Sending positions fixes that.",
            "Konsolenprogramme wie powershell.exe benötigen Tastenpositionen statt Zeichen. Deaktivieren, falls falsche Zeichen eingegeben werden.",
            "Les programmes console comme powershell.exe nécessitent des positions de touches plutôt que des caractères.",
            "Los programas de consola como powershell.exe requieren posiciones de tecla en lugar de caracteres.");

        LblScaledRdpTxt.Text = Tr("Skalowany obraz RDP", "Scaled RDP image", "Skaliertes RDP-Bild", "Image RDP mise à l'échelle", "Imagen RDP escalada");
        DescScaledRdpTxt.Text = Tr(
            "Ma znaczenie, gdy pulpit zdalny jest rysowany w innym rozmiarze niż przychodzi — przy dopasowaniu inteligentnym lub stałej rozdzielczości.",
            "Only matters when the desktop is drawn at another size than it arrives in — smart size or a fixed resolution.",
            "Nur relevant, wenn der Desktop in einer anderen Größe gezeichnet wird als empfangen.",
            "Important uniquement lorsque le bureau est affiché à une taille différente de celle reçue.",
            "Solo importa cuando el escritorio se dibuja a un tamaño distinto del recibido.");
        CbScaleAuto.Content = Tr("Automatycznie", "Automatic", "Automatisch", "Automatique", "Automático");
        CbScaleSmooth.Content = Tr("Wygładzony", "Smooth", "Geglättet", "Lissé", "Suavizado");
        CbScaleNearest.Content = Tr("Ostry (Nearest)", "Nearest (crisp)", "Scharf (Nearest)", "Net (Nearest)", "Nítido (Nearest)");

        LblCtrlWTxt.Text = Tr("Ctrl+W zamyka kartę", "Ctrl+W closes the tab", "Strg+W schließt den Tab", "Ctrl+W ferme l'onglet", "Ctrl+W cierra la pestaña");
        DescCtrlWTxt.Text = Tr(
            "Wyłączone: w sesji RDP skrót Ctrl+W trafia do zdalnego pulpitu, a kartę zamyka jej przycisk lub menu Plik.",
            "Off: in an RDP session Ctrl+W reaches the remote desktop, and the tab closes from its own button or the File menu.",
            "Aus: In einer RDP-Sitzung erreicht Strg+W den Remote-Desktop.",
            "Désactivé : dans une session RDP, Ctrl+W est transmis au bureau distant.",
            "Desactivado: en una sesión RDP, Ctrl+W llega al escritorio remoto.");

        LblShowProtoTxt.Text = Tr("Pokaż typ protokołu (RDP/SSH) na liście", "Show protocol type (RDP/SSH) in list", "Protokolltyp (RDP/SSH) in Liste anzeigen", "Afficher le type de protocole (RDP/SSH) dans la liste", "Mostrar tipo de protocolo (RDP/SSH) en la lista");
        LblLivePreviewTxt.Text = Tr("Podgląd na żywo po najechaniu kursorem na kartę", "Live preview when the pointer rests on a tab", "Live-Vorschau beim Zeigen auf einen Tab", "Aperçu en direct au survol d'un onglet", "Vista previa en vivo al pasar el cursor sobre una pestaña");
        DescLivePreviewTxt.Text = Tr(
            "Wyświetla mały podgląd nieaktywnej karty po zatrzymaniu na niej kursora.",
            "Shows a small live picture of a tab that is not on screen, after the pointer rests on it for a moment.",
            "Zeigt eine kleine Live-Vorschau eines inaktiven Tabs an.",
            "Affiche un petit aperçu en direct d'un onglet inactif au survol.",
            "Muestra una pequeña vista previa en vivo de una pestaña inactiva.");

        LblCloseDiscTxt.Text = Tr("Zamknij kartę po rozłączeniu (RDP)", "Close tab on disconnect (RDP)", "Tab bei Trennung schließen (RDP)", "Fermer l'onglet à la déconnexion (RDP)", "Cerrar pestaña al desconectar (RDP)");
        LblReopenConnTxt.Text = Tr("Przywróć połączenia z ostatniej sesji przy uruchomieniu", "Reopen last session's connections on launch", "Verbindungen der letzten Sitzung beim Start wiederherstellen", "Rouvrir les connexions de la dernière session au démarrage", "Reabrir conexiones de la última sesión al iniciar");

        LblAutoSaveTxt.Text = Tr("Zapisuj zmiany automatycznie", "Save changes automatically", "Änderungen automatisch speichern", "Enregistrer les modifications automatiquement", "Guardar cambios automáticamente");
        DescAutoSaveTxt.Text = Tr(
            "Samoczynnie zapisuje plik konfiguracji, gdy zawiera niezapisane zmiany, chroniąc przed ich utratą.",
            "Writes the configuration out on its own while it has unsaved changes, so closing a window or quitting cannot lose them.",
            "Speichert ungesicherte Änderungen automatisch, damit beim Schließen nichts verloren geht.",
            "Enregistre automatiquement la configuration lorsqu'elle contient des modifications non enregistrées.",
            "Guarda la configuración automáticamente cuando hay cambios sin guardar.");
        CbSaveOff.Content = Tr("Wyłączone", "Off", "Aus", "Désactivé", "Desactivado");
        CbSave1m.Content = Tr("Co 1 min", "Every 1 min", "Alle 1 Min.", "Toutes les 1 min", "Cada 1 min");
        CbSave5m.Content = Tr("Co 5 min", "Every 5 min", "Alle 5 Min.", "Toutes les 5 min", "Cada 5 min");
        CbSave15m.Content = Tr("Co 15 min", "Every 15 min", "Alle 15 Min.", "Toutes les 15 min", "Cada 15 min");
        CbSaveEach.Content = Tr("Po każdej zmianie", "On every change", "Bei jeder Änderung", "À chaque modification", "En cada cambio");

        LblBackupsTxt.Text = Tr("Liczba przechowywanych kopii zapasowych", "Backup copies to keep", "Aufzubewahrende Sicherungskopien", "Copies de sauvegarde à conserver", "Copias de seguridad a conservar");
        DescBackupsTxt.Text = Tr(
            "Przed każdym zapisem kopiuje plik do katalogu kopii zapasowych i usuwa najstarsze pliki powyżej limitu (jak w mRemoteNG).",
            "Every save first copies the file into the backups folder next to it, then deletes the oldest copies beyond this count — the same as mRemoteNG on Windows.",
            "Kopiert die Datei vor jedem Speichern in den Backup-Ordner und löscht ältere Kopien über diesem Limit.",
            "Copie le fichier dans le dossier de sauvegarde avant chaque enregistrement et supprime les plus anciennes copies.",
            "Copia el archivo en la carpeta de respaldos antes de cada guardado y elimina las copias más antiguas.");

        LblReopenFilesTxt.Text = Tr("Otwieraj ponownie te same pliki konfiguracji przy starcie", "Reopen the same configuration files on launch", "Dieselben Konfigurationsdateien beim Start wieder öffnen", "Rouvrir les mêmes fichiers de configuration au démarrage", "Reabrir los mismos archivos de configuración al iniciar");
        DescReopenFilesTxt.Text = Tr(
            "Przywraca ostatnio otwarte pliki połączeń przy uruchomieniu programu.",
            "Restores previously opened connection files on startup.",
            "Stellt zuletzt geöffnete Verbindungsdateien beim Start wieder her.",
            "Restaure les fichiers de connexion ouverts au démarrage.",
            "Restaura los archivos de conexión abiertos al iniciar.");

        LblWhatsNewTxt.Text = Tr("Pokaż informacje o zmianach po aktualizacji", "Show what's new after an update", "Neuerungen nach einem Update anzeigen", "Afficher les nouveautés après une mise à jour", "Mostrar novedades tras una actualización");
        DescWhatsNewTxt.Text = Tr(
            "Otwiera listę zmian jednorazowo przy pierwszym uruchomieniu nowo zainstalowanej wersji.",
            "Opens the release notes once, the first time a newly installed version runs.",
            "Öffnet die Versionshinweise einmalig beim ersten Start einer neuen Version.",
            "Ouvre les notes de version une fois au premier lancement d'une nouvelle version.",
            "Abre las notas de la versión una vez al iniciar una nueva versión.");

        LblShowPwdTxt.Text = Tr("Pokaż hasło jawnym tekstem na pasku stanu", "Show password in clear in status bar", "Passwort im Klartext in der Statusleiste anzeigen", "Afficher le mot de passe en clair dans la barre d'état", "Mostrar contraseña en texto claro en la barra de estado");

        LblMasterPwdTxt.Text = Tr("Hasło główne", "Master password", "Master-Passwort", "Mot de passe principal", "Contraseña maestra");
        DescMasterPwdTxt.Text = Tr(
            "Szyfruje zapisane hasła w pliku XML. Domyślne hasło mRemoteNG jest publicznie znane, więc warto ustawić własne.",
            "Stored passwords are encrypted with this. mRemoteNG's default passphrase is public knowledge, so with it anyone holding the file can read every password.",
            "Gespeicherte Passwörter werden damit verschlüsselt. Das Standardpasswort von mRemoteNG ist öffentlich bekannt.",
            "Les mots de passe enregistrés sont chiffrés avec ce mot de passe.",
            "Las contraseñas guardadas se cifran con esta contraseña.");
        MasterPwdStatusTxt.Text = _hasCustomMasterPassword
            ? Tr("własne", "your own", "eigenes", "personnalisé", "propia")
            : Tr("domyślne", "default", "Standard", "par défaut", "predeterminada");
        ChangeMasterPwdBtn.Content = Tr("Zmień...", "Change...", "Ändern...", "Modifier...", "Cambiar...");

        LblSharedFolderTxt.Text = Tr("Folder udostępniony (RDP)", "Shared folder (RDP)", "Freigegebener Ordner (RDP)", "Dossier partagé (RDP)", "Carpeta compartida (RDP)");
        DescSharedFolderTxt.Text = Tr(
            "Widoczny w sesji jako dysk w \\tsclient z pełnym odczytem i zapisem. Gdy puste, żaden folder nie jest udostępniany.",
            "Appears in the session as a drive under \\tsclient, readable and writable from both sides. Nothing is shared while this is empty.",
            "Erscheint in der Sitzung als Laufwerk unter \\tsclient.",
            "Apparaît dans la session comme un lecteur sous \\tsclient.",
            "Aparece en la sesión como una unidad en \\tsclient.");
        ChooseFolderBtn.Content = Tr("Wybierz...", "Choose...", "Auswählen...", "Choisir...", "Elegir...");
        if (SharedFolderTxt.Text is "brak" or "none" or "keiner" or "aucun" or "ninguno")
            SharedFolderTxt.Text = Tr("brak", "none", "keiner", "aucun", "ninguno");

        LblDiagRdpTxt.Text = Tr("Logowanie diagnostyczne (RDP)", "Diagnostic logging (RDP)", "Diagnoseprotokollierung (RDP)", "Journalisation diagnostique (RDP)", "Registro de diagnóstico (RDP)");

        MacrosHintTxt.Text = Tr(
            "Dostępne makra: %Host% %Username% %Port% %Password% %Domain% %Name%",
            "Available macros: %Host% %Username% %Port% %Password% %Domain% %Name%",
            "Verfügbare Makros: %Host% %Username% %Port% %Password% %Domain% %Name%",
            "Macros disponibles : %Host% %Username% %Port% %Password% %Domain% %Name%",
            "Macros disponibles: %Host% %Username% %Port% %Password% %Domain% %Name%");
        AddToolBtn.Content = Tr("+ Dodaj narzędzie", "+ Add tool", "+ Werkzeug hinzufügen", "+ Ajouter un outil", "+ Añadir herramienta");
        RemoveToolBtn.Content = Tr("Usuń zaznaczone", "Remove selected", "Ausgewähltes entfernen", "Supprimer la sélection", "Eliminar seleccionado");

        LblInterfaceLangTxt.Text = Tr("Język interfejsu", "Interface language", "Oberflächensprache", "Langue de l'interface", "Idioma de la interfaz");
        CbSystemLang.Content = Tr("Domyślny systemu", "System default", "Systemstandard", "Par défaut du système", "Predeterminado del sistema");
        DescLangRedrawTxt.Text = Tr(
            "Niektóre etykiety mogą zaktualizować się przy kolejnym odrysowaniu widoku.",
            "Some labels may update on next view redraw.",
            "Einige Beschriftungen werden möglicherweise beim nächsten Neuzeichnen aktualisiert.",
            "Certains libellés peuvent être mis à jour lors du prochain rafraîchissement.",
            "Algunas etiquetas pueden actualizarse en el siguiente redibujado.");

        CancelBtn.Content = Tr("Anuluj", "Cancel", "Abbrechen", "Annuler", "Cancelar");
        SaveBtn.Content = Tr("Zapisz", "Save", "Speichern", "Enregistrer", "Guardar");

        UpdateSliderLabels();
    }

    private void UpdateSliderLabels()
    {
        if (UiFontLabel is not null)
        {
            string prefix = Tr("Rozmiar czcionki interfejsu", "UI font size", "UI-Schriftgröße", "Taille de police de l'interface", "Tamaño de fuente de la interfaz");
            UiFontLabel.Text = $"{prefix}: {(int)UiFontSlider.Value}";
        }
        if (TermFontLabel is not null)
        {
            string prefix = Tr("Rozmiar czcionki terminala", "Terminal font size", "Terminal-Schriftgröße", "Taille de police du terminal", "Tamaño de fuente del terminal");
            TermFontLabel.Text = $"{prefix}: {(int)TermFontSlider.Value}";
        }
        if (RowHeightLabel is not null)
        {
            string prefix = Tr("Wysokość wiersza", "Row height", "Zeilenhöhe", "Hauteur de ligne", "Altura de fila");
            RowHeightLabel.Text = $"{prefix}: {(int)RowHeightSlider.Value}";
        }
    }

    private void Sliders_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        => UpdateSliderLabels();

    private void LangCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LangCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is string tag)
        {
            ApplySettingsLocalization(ResolveLanguageFromTag(tag));
        }
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (ViewAppearance is null) return;
        ViewAppearance.Visibility = TabAppearanceBtn.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewExternal.Visibility = TabExternalBtn.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewLanguage.Visibility = TabLanguageBtn.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetSharedFolderDisplay(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            SharedFolderTxt.Text = Tr("brak", "none", "keiner", "aucun", "ninguno");
            ClearSharedFolderBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            SharedFolderTxt.Text = path;
            SharedFolderTxt.ToolTip = path;
            ClearSharedFolderBtn.Visibility = Visibility.Visible;
        }
    }

    private void ChooseSharedFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = Tr("Wybierz folder udostępniony dla RDP (\\\\tsclient)", "Choose Shared Folder for RDP (\\\\tsclient)", "Freigegebenen Ordner für RDP wählen", "Choisir un dossier partagé RDP", "Elegir carpeta compartida RDP")
        };
        if (dlg.ShowDialog() == true)
            SetSharedFolderDisplay(dlg.FolderName);
    }

    private void ClearSharedFolder_Click(object sender, RoutedEventArgs e)
        => SetSharedFolderDisplay("");

    private void ChangeMasterPassword_Click(object sender, RoutedEventArgs e)
    {
        MasterPasswordChangeRequested = true;
        Save_Click(sender, e);
    }

    private void AddExternalTool_Click(object sender, RoutedEventArgs e)
    {
        var entry = new ExternalToolEntry { Name = "Custom tool", Command = "cmd /c %Host%" };
        _tools.Add(entry);
        ExternalToolsList.SelectedItem = entry;
    }

    private void RemoveExternalTool_Click(object sender, RoutedEventArgs e)
    {
        if (ExternalToolsList.SelectedItem is ExternalToolEntry selected)
            _tools.Remove(selected);
    }

    private static void SelectComboContent(System.Windows.Controls.ComboBox combo, string text)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem cbi &&
                string.Equals(cbi.Content?.ToString(), text, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static void SelectComboTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem cbi &&
                string.Equals(cbi.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = AppSettingsStore.Current;
        string prevLang = L10n.CurrentLanguage.ToString();

        s.UiFontSize = (int)UiFontSlider.Value;
        s.TerminalFontSize = (int)TermFontSlider.Value;
        s.RowHeight = (int)RowHeightSlider.Value;

        s.TerminalTheme = (ThemeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Dracula";
        s.NetworkCliSyntaxHighlighting = SyntaxHighlightToggle.IsChecked == true;
        s.CursorBlink = (CursorBlinkCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Medium";
        if (int.TryParse((ScrollbackCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out int sb))
            s.TerminalScrollback = sb;
        s.UpdateTabTitleFromTerminal = OscTitleToggle.IsChecked == true;

        s.SendKeystrokesAsKeyPositionsRdp = RdpKeyPositionsToggle.IsChecked == true;
        s.ScaledRdpImage = (ScaledRdpCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Automatic";
        s.CtrlWClosesTab = CtrlWCloseToggle.IsChecked == true;
        s.ShowProtocolTypeInList = ShowProtoListToggle.IsChecked == true;
        s.LivePreviewOnTabHover = LivePreviewToggle.IsChecked == true;
        s.CloseTabOnDisconnectRdp = CloseOnDisconnectToggle.IsChecked == true;
        s.ReopenLastConnectionsOnLaunch = ReopenConnectionsToggle.IsChecked == true;

        s.SaveChangesAutomatically = (AutoSaveCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Every 5 min";
        if (int.TryParse((BackupCopiesCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out int bc))
            s.BackupCopiesToKeep = bc;
        s.ReopenSameConfigFilesOnLaunch = ReopenConfigsToggle.IsChecked == true;
        s.ShowWhatsNewAfterUpdate = ShowWhatsNewToggle.IsChecked == true;
        s.ShowPasswordInClearInStatusBar = ShowClearPwdToggle.IsChecked == true;

        bool isNone = SharedFolderTxt.Text is "brak" or "none" or "keiner" or "aucun" or "ninguno";
        s.SharedFolderRdp = isNone ? "" : SharedFolderTxt.Text;
        s.DiagnosticLoggingRdp = DiagLoggingRdpToggle.IsChecked == true;

        s.ExternalTools = _tools
            .Where(t => !string.IsNullOrWhiteSpace(t.Name) && !string.IsNullOrWhiteSpace(t.Command))
            .ToList();

        string langTag = (LangCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "System";
        s.InterfaceLanguage = langTag;

        AppLanguage resolvedLang = ResolveLanguageFromTag(langTag);

        var setLangMethod = typeof(L10n).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .FirstOrDefault(m => m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(AppLanguage));
        setLangMethod?.Invoke(null, new object[] { resolvedLang });

        LanguageChanged = !string.Equals(prevLang, resolvedLang.ToString(), StringComparison.OrdinalIgnoreCase);

        AppSettingsStore.Save(s);
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
