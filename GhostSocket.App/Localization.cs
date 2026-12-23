using System;
using System.Collections.Generic;
using System.Globalization;

namespace GhostSocket.App.Services;

public enum AppLanguage
{
    English,
    Polish,
    German,
    French,
    Spanish
}

public static class L10n
{
    public static AppLanguage CurrentLanguage { get; private set; } = DetectSystemLanguage();
    private static IReadOnlyDictionary<string, string> _externalStrings =
        StringsFileLoader.Load(StringsFileLoader.GetLanguageCode(CurrentLanguage));

    public static event Action? LanguageChanged;

    private static AppLanguage DetectSystemLanguage()
    {
        string twoLetter = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
        return twoLetter switch
        {
            "pl" => AppLanguage.Polish,
            "de" => AppLanguage.German,
            "fr" => AppLanguage.French,
            "es" => AppLanguage.Spanish,
            _ => AppLanguage.English
        };
    }

    public static void SetLanguage(AppLanguage lang)
    {
        if (CurrentLanguage == lang) return;
        CurrentLanguage = lang;
        LanguageChanged?.Invoke();
    }

    public static string T(string key)
    {
        if (_externalStrings.TryGetValue(key, out var extValue))
            return extValue;
        if (Strings.TryGetValue(key, out var map) && map.TryGetValue(CurrentLanguage, out var value))
            return value;
        if (Strings.TryGetValue(key, out var fallbackMap) && fallbackMap.TryGetValue(AppLanguage.English, out var en))
            return en;
        return key;
    }

    private static readonly Dictionary<string, Dictionary<AppLanguage, string>> Strings = new()
    {
        // macOS-parity Context Menu
        ["Ctx_Edit"] = new() { [AppLanguage.English] = "Edit...", [AppLanguage.Polish] = "Edytuj...", [AppLanguage.German] = "Bearbeiten...", [AppLanguage.French] = "Modifier...", [AppLanguage.Spanish] = "Editar..." },
        ["Ctx_Connect"] = new() { [AppLanguage.English] = "Connect", [AppLanguage.Polish] = "Połącz", [AppLanguage.German] = "Verbinden", [AppLanguage.French] = "Connecter", [AppLanguage.Spanish] = "Conectar" },
        ["Ctx_ConnectAll"] = new() { [AppLanguage.English] = "Connect All in Folder", [AppLanguage.Polish] = "Połącz wszystkie w folderze", [AppLanguage.German] = "Alle im Ordner verbinden", [AppLanguage.French] = "Tout connecter dans le dossier", [AppLanguage.Spanish] = "Conectar todo en la carpeta" },
        ["Ctx_Sftp"] = new() { [AppLanguage.English] = "Transfer files (SFTP)", [AppLanguage.Polish] = "Prześlij pliki (SFTP)", [AppLanguage.German] = "Dateien übertragen (SFTP)", [AppLanguage.French] = "Transférer des fichiers (SFTP)", [AppLanguage.Spanish] = "Transferir archivos (SFTP)" },
        ["Ctx_ExtTools"] = new() { [AppLanguage.English] = "External tools", [AppLanguage.Polish] = "Narzędzia zewnętrzne", [AppLanguage.German] = "Externe Werkzeuge", [AppLanguage.French] = "Outils externes", [AppLanguage.Spanish] = "Herramientas externas" },
        ["Ctx_MoveTo"] = new() { [AppLanguage.English] = "Move to", [AppLanguage.Polish] = "Przenieś do", [AppLanguage.German] = "Verschieben nach", [AppLanguage.French] = "Déplacer vers", [AppLanguage.Spanish] = "Mover a" },
        ["Ctx_CopyTo"] = new() { [AppLanguage.English] = "Copy to", [AppLanguage.Polish] = "Kopiuj do", [AppLanguage.German] = "Kopieren nach", [AppLanguage.French] = "Copier vers", [AppLanguage.Spanish] = "Copiar a" },
        ["Ctx_RootFolder"] = new() { [AppLanguage.English] = "Root (Top Level)", [AppLanguage.Polish] = "Poziom główny (Root)", [AppLanguage.German] = "Stammverzeichnis", [AppLanguage.French] = "Racine", [AppLanguage.Spanish] = "Raíz" },
        ["Ctx_NewConnHere"] = new() { [AppLanguage.English] = "New connection here", [AppLanguage.Polish] = "Nowe połączenie tutaj", [AppLanguage.German] = "Neue Verbindung hier", [AppLanguage.French] = "Nouvelle connexion ici", [AppLanguage.Spanish] = "Nueva conexión aquí" },
        ["Ctx_NewFolderHere"] = new() { [AppLanguage.English] = "New folder here", [AppLanguage.Polish] = "Nowy folder tutaj", [AppLanguage.German] = "Neuer Ordner hier", [AppLanguage.French] = "Nouveau dossier ici", [AppLanguage.Spanish] = "Nueva carpeta aquí" },
        ["Ctx_Duplicate"] = new() { [AppLanguage.English] = "Duplicate", [AppLanguage.Polish] = "Duplikuj", [AppLanguage.German] = "Duplizieren", [AppLanguage.French] = "Dupliquer", [AppLanguage.Spanish] = "Duplicar" },
        ["Ctx_Delete"] = new() { [AppLanguage.English] = "Delete", [AppLanguage.Polish] = "Usuń", [AppLanguage.German] = "Löschen", [AppLanguage.French] = "Supprimer", [AppLanguage.Spanish] = "Eliminar" },

        // Top Menu
        ["Menu_File"] = new() { [AppLanguage.English] = "_File", [AppLanguage.Polish] = "_Plik", [AppLanguage.German] = "_Datei", [AppLanguage.French] = "_Fichier", [AppLanguage.Spanish] = "_Archivo" },
        ["Menu_Edit"] = new() { [AppLanguage.English] = "_Edit", [AppLanguage.Polish] = "_Edycja", [AppLanguage.German] = "_Bearbeiten", [AppLanguage.French] = "É_dition", [AppLanguage.Spanish] = "_Editar" },
        ["Menu_View"] = new() { [AppLanguage.English] = "_View", [AppLanguage.Polish] = "_Widok", [AppLanguage.German] = "_Ansicht", [AppLanguage.French] = "_Affichage", [AppLanguage.Spanish] = "_Ver" },
        ["Menu_Tools"] = new() { [AppLanguage.English] = "_Tools", [AppLanguage.Polish] = "_Narzędzia", [AppLanguage.German] = "_Werkzeuge", [AppLanguage.French] = "_Outils", [AppLanguage.Spanish] = "_Herramientas" },
        ["Menu_Help"] = new() { [AppLanguage.English] = "_Help", [AppLanguage.Polish] = "_Pomoc", [AppLanguage.German] = "_Hilfe", [AppLanguage.French] = "_Aide", [AppLanguage.Spanish] = "_Ayuda" },

        // File Menu
        ["File_NewDb"] = new() { [AppLanguage.English] = "New Connection Database", [AppLanguage.Polish] = "Nowa baza połączeń", [AppLanguage.German] = "Neue Verbindungsdatenbank", [AppLanguage.French] = "Nouvelle base de connexions", [AppLanguage.Spanish] = "Nueva base de conexiones" },
        ["File_Open"] = new() { [AppLanguage.English] = "Open Connection File (confCons.xml)...", [AppLanguage.Polish] = "Otwórz plik połączeń (confCons.xml)...", [AppLanguage.German] = "Verbindungsdatei öffnen (confCons.xml)...", [AppLanguage.French] = "Ouvrir un fichier de connexions...", [AppLanguage.Spanish] = "Abrir archivo de conexiones..." },
        ["File_Save"] = new() { [AppLanguage.English] = "Save", [AppLanguage.Polish] = "Zapisz", [AppLanguage.German] = "Speichern", [AppLanguage.French] = "Enregistrer", [AppLanguage.Spanish] = "Guardar" },
        ["File_SaveAs"] = new() { [AppLanguage.English] = "Save As...", [AppLanguage.Polish] = "Zapisz jako...", [AppLanguage.German] = "Speichern unter...", [AppLanguage.French] = "Enregistrer sous...", [AppLanguage.Spanish] = "Guardar como..." },
        ["File_ImportRts"] = new() { [AppLanguage.English] = "Import from Royal TS (.rtsz)...", [AppLanguage.Polish] = "Importuj z Royal TS (.rtsz)...", [AppLanguage.German] = "Aus Royal TS importieren (.rtsz)...", [AppLanguage.French] = "Importer depuis Royal TS (.rtsz)...", [AppLanguage.Spanish] = "Importar desde Royal TS (.rtsz)..." },
        ["File_MergeXml"] = new() { [AppLanguage.English] = "Merge from XML File...", [AppLanguage.Polish] = "Scal z innego pliku XML...", [AppLanguage.German] = "Aus XML-Datei zusammenführen...", [AppLanguage.French] = "Fusionner depuis un fichier XML...", [AppLanguage.Spanish] = "Combinar desde archivo XML..." },
        ["File_Exit"] = new() { [AppLanguage.English] = "Exit", [AppLanguage.Polish] = "Zakończ", [AppLanguage.German] = "Beenden", [AppLanguage.French] = "Quitter", [AppLanguage.Spanish] = "Salir" },

        // Edit Menu
        ["Edit_Connect"] = new() { [AppLanguage.English] = "Connect", [AppLanguage.Polish] = "Połącz", [AppLanguage.German] = "Verbinden", [AppLanguage.French] = "Connecter", [AppLanguage.Spanish] = "Conectar" },
        ["Edit_NewConn"] = new() { [AppLanguage.English] = "New Connection", [AppLanguage.Polish] = "Nowe połączenie", [AppLanguage.German] = "Neue Verbindung", [AppLanguage.French] = "Nouvelle connexion", [AppLanguage.Spanish] = "Nueva conexión" },
        ["Edit_NewFolder"] = new() { [AppLanguage.English] = "New Folder", [AppLanguage.Polish] = "Nowy folder", [AppLanguage.German] = "Neuer Ordner", [AppLanguage.French] = "Nouveau dossier", [AppLanguage.Spanish] = "Nueva carpeta" },
        ["Edit_Settings"] = new() { [AppLanguage.English] = "Settings / Properties...", [AppLanguage.Polish] = "Właściwości...", [AppLanguage.German] = "Eigenschaften...", [AppLanguage.French] = "Propriétés...", [AppLanguage.Spanish] = "Propiedades..." },
        ["Edit_Duplicate"] = new() { [AppLanguage.English] = "Duplicate", [AppLanguage.Polish] = "Duplikuj", [AppLanguage.German] = "Duplizieren", [AppLanguage.French] = "Dupliquer", [AppLanguage.Spanish] = "Duplicar" },
        ["Edit_MoveUp"] = new() { [AppLanguage.English] = "Move Up", [AppLanguage.Polish] = "Przenieś w górę", [AppLanguage.German] = "Nach oben", [AppLanguage.French] = "Monter", [AppLanguage.Spanish] = "Subir" },
        ["Edit_MoveDown"] = new() { [AppLanguage.English] = "Move Down", [AppLanguage.Polish] = "Przenieś w dół", [AppLanguage.German] = "Nach unten", [AppLanguage.French] = "Descendre", [AppLanguage.Spanish] = "Bajar" },
        ["Edit_Delete"] = new() { [AppLanguage.English] = "Delete", [AppLanguage.Polish] = "Usuń", [AppLanguage.German] = "Löschen", [AppLanguage.French] = "Supprimer", [AppLanguage.Spanish] = "Eliminar" },

        // View Menu
        ["View_ToggleSidebar"] = new() { [AppLanguage.English] = "Show / Hide Connections Sidebar", [AppLanguage.Polish] = "Pokaż / Ukryj panel połączeń", [AppLanguage.German] = "Seitenleiste ein-/ausblenden", [AppLanguage.French] = "Afficher / Masquer le panneau", [AppLanguage.Spanish] = "Mostrar / Ocultar panel" },
        ["View_ExpandAll"] = new() { [AppLanguage.English] = "Expand All Folders", [AppLanguage.Polish] = "Rozwiń wszystkie foldery", [AppLanguage.German] = "Alle Ordner erweitern", [AppLanguage.French] = "Développer tous les dossiers", [AppLanguage.Spanish] = "Expandir todas las carpetas" },
        ["View_CollapseAll"] = new() { [AppLanguage.English] = "Collapse All Folders", [AppLanguage.Polish] = "Zwiń wszystkie foldery", [AppLanguage.German] = "Alle Ordner reduzieren", [AppLanguage.French] = "Réduire tous les dossiers", [AppLanguage.Spanish] = "Contraer todas las carpetas" },
        ["View_SortTree"] = new() { [AppLanguage.English] = "Sort Tree Alphabetically (A–Z)", [AppLanguage.Polish] = "Sortuj drzewo alfabetycznie (A–Z)", [AppLanguage.German] = "Alphabetisch sortieren (A–Z)", [AppLanguage.French] = "Trier par ordre alphabétique", [AppLanguage.Spanish] = "Ordenar alfabéticamente" },
        ["View_SortFolder"] = new() { [AppLanguage.English] = "Sort Folder A–Z", [AppLanguage.Polish] = "Sortuj folder A–Z", [AppLanguage.German] = "Ordner sortieren A–Z", [AppLanguage.French] = "Trier le dossier A–Z", [AppLanguage.Spanish] = "Ordenar carpeta A–Z" },
        ["View_Language"] = new() { [AppLanguage.English] = "Language", [AppLanguage.Polish] = "Język interfejsu", [AppLanguage.German] = "Sprache", [AppLanguage.French] = "Langue", [AppLanguage.Spanish] = "Idioma" },

        // Tools & Help
        ["Tools_Vault"] = new() { [AppLanguage.English] = "Credential Vault", [AppLanguage.Polish] = "Magazyn haseł", [AppLanguage.German] = "Anmeldeinformations-Tresor", [AppLanguage.French] = "Coffre-fort d'identifiants", [AppLanguage.Spanish] = "Bóveda de credenciales" },
        ["Tools_MasterPass"] = new() { [AppLanguage.English] = "Change XML Master Password...", [AppLanguage.Polish] = "Zmień hasło główne pliku XML...", [AppLanguage.German] = "XML-Masterpasswort ändern...", [AppLanguage.French] = "Changer le mot de passe maître XML...", [AppLanguage.Spanish] = "Cambiar contraseña maestra XML..." },
        ["Tools_Backups"] = new() { [AppLanguage.English] = "Open Backups Folder", [AppLanguage.Polish] = "Otwórz folder kopii zapasowych", [AppLanguage.German] = "Sicherungsordner öffnen", [AppLanguage.French] = "Ouvrir le dossier de sauvegardes", [AppLanguage.Spanish] = "Abrir carpeta de copias de seguridad" },
        ["Help_About"] = new() { [AppLanguage.English] = "About GhostSocket", [AppLanguage.Polish] = "O programie GhostSocket", [AppLanguage.German] = "Über GhostSocket", [AppLanguage.French] = "À propos de GhostSocket", [AppLanguage.Spanish] = "Acerca de GhostSocket" },

        // Toolbar & Main Window
        ["Toolbar_Open"] = new() { [AppLanguage.English] = "Open", [AppLanguage.Polish] = "Otwórz", [AppLanguage.German] = "Öffnen", [AppLanguage.French] = "Ouvrir", [AppLanguage.Spanish] = "Abrir" },
        ["Toolbar_Import"] = new() { [AppLanguage.English] = "Import", [AppLanguage.Polish] = "Importuj", [AppLanguage.German] = "Importieren", [AppLanguage.French] = "Importer", [AppLanguage.Spanish] = "Importar" },
        ["Toolbar_Settings"] = new() { [AppLanguage.English] = "Settings", [AppLanguage.Polish] = "Właściwości", [AppLanguage.German] = "Eigenschaften", [AppLanguage.French] = "Propriétés", [AppLanguage.Spanish] = "Propiedades" },
        ["Toolbar_Unsaved"] = new() { [AppLanguage.English] = "Unsaved file", [AppLanguage.Polish] = "Niezapisany plik", [AppLanguage.German] = "Ungespeicherte Datei", [AppLanguage.French] = "Fichier non enregistré", [AppLanguage.Spanish] = "Archivo sin guardar" },
        ["Toolbar_SessionLog"] = new() { [AppLanguage.English] = "Session Log", [AppLanguage.Polish] = "Log sesji", [AppLanguage.German] = "Sitzungsprotokoll", [AppLanguage.French] = "Journal de session", [AppLanguage.Spanish] = "Registro de sesión" },
        ["SessionLog_Start"] = new() { [AppLanguage.English] = "Start Recording Log", [AppLanguage.Polish] = "Rozpocznij nagrywanie logu", [AppLanguage.German] = "Protokollierung starten", [AppLanguage.French] = "Démarrer l'enregistrement", [AppLanguage.Spanish] = "Iniciar registro" },
        ["SessionLog_Stop"] = new() { [AppLanguage.English] = "Stop Recording Log", [AppLanguage.Polish] = "Zatrzymaj nagrywanie logu", [AppLanguage.German] = "Protokollierung stoppen", [AppLanguage.French] = "Arrêter l'enregistrement", [AppLanguage.Spanish] = "Detener registro" },
        ["SessionLog_Timestamps"] = new() { [AppLanguage.English] = "Timestamps", [AppLanguage.Polish] = "Znaczniki czasu", [AppLanguage.German] = "Zeitstempel", [AppLanguage.French] = "Horodatage", [AppLanguage.Spanish] = "Marcas de tiempo" },
        ["SessionLog_MaskSecrets"] = new() { [AppLanguage.English] = "Mask Secrets", [AppLanguage.Polish] = "Maskuj hasła", [AppLanguage.German] = "Geheimnisse maskieren", [AppLanguage.French] = "Masquer les secrets", [AppLanguage.Spanish] = "Ocultar secretos" },
        ["SessionLog_Reveal"] = new() { [AppLanguage.English] = "Reveal Log File in Explorer", [AppLanguage.Polish] = "Pokaż plik logu w Eksploratorze", [AppLanguage.German] = "Protokolldatei im Explorer anzeigen", [AppLanguage.French] = "Afficher dans l'Explorateur", [AppLanguage.Spanish] = "Mostrar en el Explorador" },
        ["StatusBar_NoSelection"] = new() { [AppLanguage.English] = "No selection", [AppLanguage.Polish] = "Brak zaznaczenia", [AppLanguage.German] = "Keine Auswahl", [AppLanguage.French] = "Aucune sélection", [AppLanguage.Spanish] = "Sin selección" },
        ["StatusBar_Name"] = new() { [AppLanguage.English] = "Name", [AppLanguage.Polish] = "Nazwa", [AppLanguage.German] = "Name", [AppLanguage.French] = "Nom", [AppLanguage.Spanish] = "Nombre" },
        ["StatusBar_Host"] = new() { [AppLanguage.English] = "Host", [AppLanguage.Polish] = "Host", [AppLanguage.German] = "Host", [AppLanguage.French] = "Hôte", [AppLanguage.Spanish] = "Host" },
        ["StatusBar_User"] = new() { [AppLanguage.English] = "User", [AppLanguage.Polish] = "Użytkownik", [AppLanguage.German] = "Benutzer", [AppLanguage.French] = "Utilisateur", [AppLanguage.Spanish] = "Usuario" },
        ["StatusBar_Domain"] = new() { [AppLanguage.English] = "Domain", [AppLanguage.Polish] = "Domena", [AppLanguage.German] = "Domäne", [AppLanguage.French] = "Domaine", [AppLanguage.Spanish] = "Dominio" },
        ["StatusBar_Copy"] = new() { [AppLanguage.English] = "Copy", [AppLanguage.Polish] = "Kopiuj", [AppLanguage.German] = "Kopieren", [AppLanguage.French] = "Copier", [AppLanguage.Spanish] = "Copiar" },
        ["StatusBar_Elements"] = new() { [AppLanguage.English] = "items", [AppLanguage.Polish] = "elem.", [AppLanguage.German] = "Elem.", [AppLanguage.French] = "élém.", [AppLanguage.Spanish] = "elem." },
        ["Find_Placeholder"] = new() { [AppLanguage.English] = "Find in terminal buffer...", [AppLanguage.Polish] = "Szukaj w buforze terminala...", [AppLanguage.German] = "Im Terminalpuffer suchen...", [AppLanguage.French] = "Rechercher dans le terminal...", [AppLanguage.Spanish] = "Buscar en el terminal..." },
        ["Find_Button"] = new() { [AppLanguage.English] = "Find", [AppLanguage.Polish] = "Szukaj", [AppLanguage.German] = "Suchen", [AppLanguage.French] = "Rechercher", [AppLanguage.Spanish] = "Buscar" },
        ["Find_CaseSensitive"] = new() { [AppLanguage.English] = "Case Sensitive", [AppLanguage.Polish] = "Wielkość liter", [AppLanguage.German] = "Groß-/Kleinschreibung", [AppLanguage.French] = "Respecter la casse", [AppLanguage.Spanish] = "Mayús./minús." },
        ["Find_NoMatches"] = new() { [AppLanguage.English] = "0 matches", [AppLanguage.Polish] = "0 wyników", [AppLanguage.German] = "0 Treffer", [AppLanguage.French] = "0 résultat", [AppLanguage.Spanish] = "0 resultados" },
        ["Find_Close"] = new() { [AppLanguage.English] = "Close search (Ctrl+F)", [AppLanguage.Polish] = "Zamknij szukanie (Ctrl+F)", [AppLanguage.German] = "Suche schließen (Strg+F)", [AppLanguage.French] = "Fermer la recherche (Ctrl+F)", [AppLanguage.Spanish] = "Cerrar búsqueda (Ctrl+F)" },
        ["Status_Ready"] = new() { [AppLanguage.English] = "Ready", [AppLanguage.Polish] = "Gotowy", [AppLanguage.German] = "Bereit", [AppLanguage.French] = "Prêt", [AppLanguage.Spanish] = "Listo" },
        ["Status_Loaded"] = new() { [AppLanguage.English] = "Loaded", [AppLanguage.Polish] = "Wczytano", [AppLanguage.German] = "Geladen", [AppLanguage.French] = "Chargé", [AppLanguage.Spanish] = "Cargado" },
        ["Status_Saved"] = new() { [AppLanguage.English] = "Saved", [AppLanguage.Polish] = "Zapisano", [AppLanguage.German] = "Gespeichert", [AppLanguage.French] = "Enregistré", [AppLanguage.Spanish] = "Guardado" },
        ["Status_Connections"] = new() { [AppLanguage.English] = "connections", [AppLanguage.Polish] = "połączeń", [AppLanguage.German] = "Verbindungen", [AppLanguage.French] = "connexions", [AppLanguage.Spanish] = "conexiones" },
        ["Search_Placeholder"] = new() { [AppLanguage.English] = "Search connections...", [AppLanguage.Polish] = "Szukaj połączeń...", [AppLanguage.German] = "Verbindungen suchen...", [AppLanguage.French] = "Rechercher des connexions...", [AppLanguage.Spanish] = "Buscar conexiones..." },
        ["Empty_OpenBtn"] = new() { [AppLanguage.English] = "Open confCons.xml", [AppLanguage.Polish] = "Otwórz confCons.xml", [AppLanguage.German] = "confCons.xml öffnen", [AppLanguage.French] = "Ouvrir confCons.xml", [AppLanguage.Spanish] = "Abrir confCons.xml" },
        ["Empty_Subtitle"] = new()
        {
            [AppLanguage.English] = "Double-click any connection in the sidebar to open a native RDP, SSH2, Telnet, or HTTP/HTTPS session.",
            [AppLanguage.Polish] = "Kliknij dwukrotnie dowolne połączenie na liście po lewej stronie, aby otworzyć natywną sesję RDP, SSH2, Telnet lub HTTP/HTTPS.",
            [AppLanguage.German] = "Doppelklicken Sie auf eine Verbindung in der Seitenleiste, um eine native RDP-, SSH2-, Telnet- oder HTTP/HTTPS-Sitzung zu öffnen.",
            [AppLanguage.French] = "Double-cliquez sur une connexion dans la barre latérale pour ouvrir une session native RDP, SSH2, Telnet ou HTTP/HTTPS.",
            [AppLanguage.Spanish] = "Haga doble clic en cualquier conexión en la barra lateral para abrir una sesión nativa RDP, SSH2, Telnet o HTTP/HTTPS."
        },

        // Password Prompt
        ["Pass_Title"] = new() { [AppLanguage.English] = "Password Required", [AppLanguage.Polish] = "Wymagane hasło", [AppLanguage.German] = "Passwort erforderlich", [AppLanguage.French] = "Mot de passe requis", [AppLanguage.Spanish] = "Contraseña requerida" },
        ["Pass_FilePrompt"] = new() { [AppLanguage.English] = "Enter master password for:", [AppLanguage.Polish] = "Podaj hasło główne dla pliku:", [AppLanguage.German] = "Masterpasswort eingeben für:", [AppLanguage.French] = "Entrez le mot de passe maître pour :", [AppLanguage.Spanish] = "Introduzca la contraseña maestra para:" },
        ["Pass_Placeholder"] = new() { [AppLanguage.English] = "Password...", [AppLanguage.Polish] = "Hasło...", [AppLanguage.German] = "Passwort...", [AppLanguage.French] = "Mot de passe...", [AppLanguage.Spanish] = "Contraseña..." },
        ["Pass_Unlock"] = new() { [AppLanguage.English] = "Unlock", [AppLanguage.Polish] = "Odblokuj", [AppLanguage.German] = "Entsperren", [AppLanguage.French] = "Déverrouiller", [AppLanguage.Spanish] = "Desbloquear" },

        // Node Editor Window
        ["Ed_FolderTitle"] = new() { [AppLanguage.English] = "Folder settings", [AppLanguage.Polish] = "Właściwości folderu", [AppLanguage.German] = "Ordnereinstellungen", [AppLanguage.French] = "Paramètres du dossier", [AppLanguage.Spanish] = "Configuración de carpeta" },
        ["Ed_HostTitle"] = new() { [AppLanguage.English] = "Host settings", [AppLanguage.Polish] = "Właściwości hosta", [AppLanguage.German] = "Hosteinstellungen", [AppLanguage.French] = "Paramètres de l'hôte", [AppLanguage.Spanish] = "Configuración del host" },
        ["Ed_TabGeneral"] = new() { [AppLanguage.English] = "General", [AppLanguage.Polish] = "Ogólne", [AppLanguage.German] = "Allgemein", [AppLanguage.French] = "Général", [AppLanguage.Spanish] = "General" },
        ["Ed_TabConnection"] = new() { [AppLanguage.English] = "Connection", [AppLanguage.Polish] = "Połączenie", [AppLanguage.German] = "Verbindung", [AppLanguage.French] = "Connexion", [AppLanguage.Spanish] = "Conexión" },
        ["Ed_TabCredentials"] = new() { [AppLanguage.English] = "Credentials", [AppLanguage.Polish] = "Poświadczenia", [AppLanguage.German] = "Anmeldedaten", [AppLanguage.French] = "Identifiants", [AppLanguage.Spanish] = "Credenciales" },
        ["Ed_TabAppearance"] = new() { [AppLanguage.English] = "Appearance", [AppLanguage.Polish] = "Wygląd", [AppLanguage.German] = "Darstellung", [AppLanguage.French] = "Apparence", [AppLanguage.Spanish] = "Apariencia" },
        ["Ed_TabRdp"] = new() { [AppLanguage.English] = "RDP / Gateway", [AppLanguage.Polish] = "RDP / Brama", [AppLanguage.German] = "RDP / Gateway", [AppLanguage.French] = "RDP / Passerelle", [AppLanguage.Spanish] = "RDP / Puerta de enlace" },

        ["Ed_DisplayName"] = new() { [AppLanguage.English] = "Display Name", [AppLanguage.Polish] = "Nazwa wyświetlana", [AppLanguage.German] = "Anzeigename", [AppLanguage.French] = "Nom d'affichage", [AppLanguage.Spanish] = "Nombre para mostrar" },
        ["Ed_Panel"] = new() { [AppLanguage.English] = "Tab Group / Panel", [AppLanguage.Polish] = "Grupa zakładek / Panel", [AppLanguage.German] = "Registerkartengruppe", [AppLanguage.French] = "Groupe d'onglets", [AppLanguage.Spanish] = "Grupo de pestañas" },
        ["Ed_Description"] = new() { [AppLanguage.English] = "Description", [AppLanguage.Polish] = "Opis", [AppLanguage.German] = "Beschreibung", [AppLanguage.French] = "Description", [AppLanguage.Spanish] = "Descripción" },
        ["Ed_ExtApp"] = new() { [AppLanguage.English] = "External Tool", [AppLanguage.Polish] = "Narzędzie zewnętrzne", [AppLanguage.German] = "Externes Tool", [AppLanguage.French] = "Outil externe", [AppLanguage.Spanish] = "Herramienta externa" },
        ["Ed_Protocol"] = new() { [AppLanguage.English] = "Protocol", [AppLanguage.Polish] = "Protokół", [AppLanguage.German] = "Protokoll", [AppLanguage.French] = "Protocole", [AppLanguage.Spanish] = "Protocolo" },
        ["Ed_DefaultProtocol"] = new() { [AppLanguage.English] = "Default Protocol", [AppLanguage.Polish] = "Domyślny protokół", [AppLanguage.German] = "Standardprotokoll", [AppLanguage.French] = "Protocole par défaut", [AppLanguage.Spanish] = "Protocolo predeterminado" },
        ["Ed_Host"] = new() { [AppLanguage.English] = "Hostname / IP", [AppLanguage.Polish] = "Adres hosta / IP", [AppLanguage.German] = "Hostname / IP", [AppLanguage.French] = "Nom d'hôte / IP", [AppLanguage.Spanish] = "Nombre de host / IP" },
        ["Ed_Port"] = new() { [AppLanguage.English] = "Port", [AppLanguage.Polish] = "Port", [AppLanguage.German] = "Port", [AppLanguage.French] = "Port", [AppLanguage.Spanish] = "Puerto" },
        ["Ed_Inherit"] = new() { [AppLanguage.English] = "Inherit", [AppLanguage.Polish] = "Dziedzicz", [AppLanguage.German] = "Erben", [AppLanguage.French] = "Hériter", [AppLanguage.Spanish] = "Heredar" },
        ["Ed_JumpHost"] = new() { [AppLanguage.English] = "SSH Jump Host", [AppLanguage.Polish] = "Host przesiadkowy SSH", [AppLanguage.German] = "SSH-Jump-Host", [AppLanguage.French] = "Hôte de rebond SSH", [AppLanguage.Spanish] = "Host de salto SSH" },
        ["Ed_OpeningCmd"] = new() { [AppLanguage.English] = "Opening Command", [AppLanguage.Polish] = "Polecenie startowe", [AppLanguage.German] = "Startbefehl", [AppLanguage.French] = "Commande de démarrage", [AppLanguage.Spanish] = "Comando inicial" },

        ["Ed_CredSource"] = new() { [AppLanguage.English] = "Credential Source", [AppLanguage.Polish] = "Źródło poświadczeń", [AppLanguage.German] = "Anmeldequelle", [AppLanguage.French] = "Source d'identifiants", [AppLanguage.Spanish] = "Origen de credenciales" },
        ["Ed_CredCustom"] = new() { [AppLanguage.English] = "Custom (Username & Password)", [AppLanguage.Polish] = "Własne (Użytkownik i hasło)", [AppLanguage.German] = "Benutzerdefiniert (Benutzer & Passwort)", [AppLanguage.French] = "Personnalisé (Utilisateur et mot de passe)", [AppLanguage.Spanish] = "Personalizado (Usuario y contraseña)" },
        ["Ed_CredNone"] = new() { [AppLanguage.English] = "None (Prompt on connect)", [AppLanguage.Polish] = "Brak (Pytaj przy połączeniu)", [AppLanguage.German] = "Keine (Beim Verbinden fragen)", [AppLanguage.French] = "Aucun (Demander à la connexion)", [AppLanguage.Spanish] = "Ninguno (Preguntar al conectar)" },
        ["Ed_Username"] = new() { [AppLanguage.English] = "Username", [AppLanguage.Polish] = "Użytkownik", [AppLanguage.German] = "Benutzername", [AppLanguage.French] = "Nom d'utilisateur", [AppLanguage.Spanish] = "Usuario" },
        ["Ed_Domain"] = new() { [AppLanguage.English] = "Domain", [AppLanguage.Polish] = "Domena", [AppLanguage.German] = "Domäne", [AppLanguage.French] = "Domaine", [AppLanguage.Spanish] = "Dominio" },
        ["Ed_Password"] = new() { [AppLanguage.English] = "Password", [AppLanguage.Polish] = "Hasło", [AppLanguage.German] = "Passwort", [AppLanguage.French] = "Mot de passe", [AppLanguage.Spanish] = "Contraseña" },

        ["Ed_ResetSize"] = new() { [AppLanguage.English] = "Reset size", [AppLanguage.Polish] = "Resetuj rozmiar", [AppLanguage.German] = "Größe zurücksetzen", [AppLanguage.French] = "Réinitialiser la taille", [AppLanguage.Spanish] = "Restablecer tamaño" },
        ["Ed_Discard"] = new() { [AppLanguage.English] = "Discard", [AppLanguage.Polish] = "Anuluj", [AppLanguage.German] = "Verwerfen", [AppLanguage.French] = "Annuler", [AppLanguage.Spanish] = "Descartar" },
        ["Ed_ApplyClose"] = new() { [AppLanguage.English] = "Apply and close", [AppLanguage.Polish] = "Zastosuj i zamknij", [AppLanguage.German] = "Übernehmen & schließen", [AppLanguage.French] = "Appliquer et fermer", [AppLanguage.Spanish] = "Aplicar y cerrar" },

        // Dialogs & Buttons
        ["Dialog_UnsavedTitle"] = new() { [AppLanguage.English] = "Unsaved Changes", [AppLanguage.Polish] = "Niezapisane zmiany", [AppLanguage.German] = "Ungespeicherte Änderungen", [AppLanguage.French] = "Modifications non enregistrées", [AppLanguage.Spanish] = "Cambios sin guardar" },
        ["Dialog_UnsavedBody"] = new() { [AppLanguage.English] = "You have unsaved changes in your connection tree. Save before closing?", [AppLanguage.Polish] = "Masz niezapisane zmiany w drzewie połączeń. Zapisać przed zamknięciem?", [AppLanguage.German] = "Sie haben ungespeicherte Änderungen. Vor dem Schließen speichern?", [AppLanguage.French] = "Vous avez des modifications non enregistrées. Enregistrer avant de fermer ?", [AppLanguage.Spanish] = "Tiene cambios sin guardar. ¿Guardar antes de cerrar?" },
        ["Dialog_DeleteTitle"] = new() { [AppLanguage.English] = "Confirm Delete", [AppLanguage.Polish] = "Potwierdzenie usunięcia", [AppLanguage.German] = "Löschen bestätigen", [AppLanguage.French] = "Confirmer la suppression", [AppLanguage.Spanish] = "Confirmar eliminación" },
        ["Btn_Yes"] = new() { [AppLanguage.English] = "Yes", [AppLanguage.Polish] = "Tak", [AppLanguage.German] = "Ja", [AppLanguage.French] = "Oui", [AppLanguage.Spanish] = "Sí" },
        ["Btn_No"] = new() { [AppLanguage.English] = "No", [AppLanguage.Polish] = "Nie", [AppLanguage.German] = "Nein", [AppLanguage.French] = "Non", [AppLanguage.Spanish] = "No" },
        ["Btn_Cancel"] = new() { [AppLanguage.English] = "Cancel", [AppLanguage.Polish] = "Anuluj", [AppLanguage.German] = "Abbrechen", [AppLanguage.French] = "Annuler", [AppLanguage.Spanish] = "Cancelar" },
        ["Btn_Ok"] = new() { [AppLanguage.English] = "OK", [AppLanguage.Polish] = "OK", [AppLanguage.German] = "OK", [AppLanguage.French] = "OK", [AppLanguage.Spanish] = "Aceptar" }
    };
}

