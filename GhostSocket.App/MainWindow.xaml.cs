using MenuItem = System.Windows.Controls.MenuItem;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GhostSocket.App.Controls;
using GhostSocket.App.Services;
using GhostSocket.Core;
using Microsoft.Web.WebView2.Wpf;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using TextBlock = System.Windows.Controls.TextBlock;
using TreeViewItem = System.Windows.Controls.TreeViewItem;

namespace GhostSocket.App;

public partial class MainWindow : FluentWindow
{
    private ConfCons _document = new(confVersion: "2.8");
    private string? _currentFilePath;
    private string _xmlPassword = MRNGCrypto.DefaultPassword;
    private bool _isDirty;
    private GridLength _lastSidebarWidth = GridLength.Auto;
    private bool _sidebarUserResized;
    private bool _statusBarPasswordVisible;
    private string? _statusBarPasswordNodeId;

    public MainWindow()
    {
        var savedLang = AppSettingsWindow.ResolveLanguageFromTag(GhostSocket.App.Services.AppSettingsStore.Current.InterfaceLanguage);
        L10n.SetLanguage(savedLang);
        InitializeComponent();
            AddHandler(FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler((_, e) =>
            {
                if (e.OriginalSource is TreeViewItem) e.Handled = true;
            }), true); try { var pngFile = System.IO.Path.Combine(AppContext.BaseDirectory, "Resources", "GhostSocket.png"); if (System.IO.File.Exists(pngFile)) Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(pngFile, UriKind.Absolute)); } catch { }
        Width = Math.Clamp(SystemParameters.WorkArea.Width * 0.68, 960, 1220);
        Height = Math.Clamp(SystemParameters.WorkArea.Height * 0.72, 600, 760);

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Open, (_, _) => OpenFile_Click(this, new RoutedEventArgs())));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => SaveFile_Click(this, new RoutedEventArgs())));

        L10n.LanguageChanged += ApplyLocalization;
        ApplyLocalization();
        if (IsLoaded) EnforceToolbarMinimumWidth();
        LoadDefaultOrSampleTree();
        Closing += OnMainWindowClosing;
        Loaded += (_, _) => { EnforceToolbarMinimumWidth(); AutoFitSidebarToContent(); };
        SizeChanged += (_, _) => { if (!_sidebarUserResized) AutoFitSidebarToContent(); };
        ConnectionsTree.PreviewMouseRightButtonDown += ConnectionTree_PreviewMouseRightButtonDown;
        ConnectionsTree.ContextMenu = new ContextMenu();
        ConnectionsTree.ContextMenuOpening += ConnectionTree_ContextMenuOpening;
}

    private void ApplyLocalization()
    {
        MenuFile.Header = L10n.T("Menu_File");
        MenuEdit.Header = L10n.T("Menu_Edit");
        MenuView.Header = L10n.T("Menu_View");
        MenuTools.Header = L10n.T("Menu_Tools");
        MenuHelp.Header = L10n.T("Menu_Help");

        MenuFileNewDb.Header = L10n.T("File_NewDb");
        MenuFileOpen.Header = L10n.T("File_Open");
        MenuFileSave.Header = L10n.T("File_Save");
        MenuFileSaveAs.Header = L10n.T("File_SaveAs");
        MenuFileImportRts.Header = L10n.T("File_ImportRts");
        MenuFileMergeXml.Header = L10n.T("File_MergeXml");
        MenuFileExit.Header = L10n.T("File_Exit");

        MenuEditConnect.Header = L10n.T("Edit_Connect");
        MenuEditNewConn.Header = L10n.T("Edit_NewConn");
        MenuEditNewFolder.Header = L10n.T("Edit_NewFolder");
        MenuEditSettings.Header = L10n.T("Edit_Settings");
        MenuEditDuplicate.Header = L10n.T("Edit_Duplicate");
        MenuEditMoveUp.Header = L10n.T("Edit_MoveUp");
        MenuEditMoveDown.Header = L10n.T("Edit_MoveDown");
        MenuEditDelete.Header = L10n.T("Edit_Delete");

        ToggleSidebarMenu.Header = L10n.T("View_ToggleSidebar");
        MenuViewExpandAll.Header = L10n.T("View_ExpandAll");
        MenuViewCollapseAll.Header = L10n.T("View_CollapseAll");
        MenuViewSortTree.Header = L10n.T("View_SortTree");
        MenuViewLanguage.Header = L10n.T("View_Language");

        MenuToolsVault.Header = "🔑 " + L10n.T("Tools_Vault");
        MenuToolsMasterPass.Header = L10n.T("Tools_MasterPass");
        MenuToolsBackups.Header = L10n.T("Tools_Backups");
        MenuHelpAbout.Header = L10n.T("Help_About");

        LangEnItem.IsChecked = L10n.CurrentLanguage == AppLanguage.English;
        LangPlItem.IsChecked = L10n.CurrentLanguage == AppLanguage.Polish;
        LangDeItem.IsChecked = L10n.CurrentLanguage == AppLanguage.German;
        LangFrItem.IsChecked = L10n.CurrentLanguage == AppLanguage.French;
        LangEsItem.IsChecked = L10n.CurrentLanguage == AppLanguage.Spanish;

        ToolbarVaultBtn.Content = "🔑 " + L10n.T("Tools_Vault").TrimEnd('.');
        MenuHelpUpdates.Header = L10n.CurrentLanguage switch
        {
            AppLanguage.Polish => "Sprawdź aktualizacje...",
            AppLanguage.German => "Nach Updates suchen...",
            AppLanguage.French => "Vérifier les mises à jour...",
            AppLanguage.Spanish => "Buscar actualizaciones...",
            _ => "Check for Updates..."
        };
        AppSettingsBtn.Content = "⚙️ " + (L10n.CurrentLanguage switch
        {
            AppLanguage.Polish => "Ustawienia",
            AppLanguage.German => "Einstellungen",
            AppLanguage.French => "Paramètres",
            AppLanguage.Spanish => "Configuración",
            _ => "Settings"
        });
        SplitViewBtn.Content = "◫ " + (L10n.CurrentLanguage switch
        {
            AppLanguage.Polish => "Podziel widok",
            AppLanguage.German => "Geteilte Ansicht",
            AppLanguage.French => "Vue scindée",
            AppLanguage.Spanish => "Vista dividida",
            _ => "Split View"
        });
        MultiExecToggleBtn.Content = "⌨ MultiExec";
        if (ToolbarFindBtn is not null)
            ToolbarFindBtn.ToolTip = L10n.CurrentLanguage switch
            {
                AppLanguage.Polish => "Szukaj w aktywnej sesji SSH (Ctrl+F)",
                AppLanguage.German => "In aktiver SSH-Sitzung suchen (Strg+F)",
                AppLanguage.French => "Rechercher dans la session SSH active (Ctrl+F)",
                AppLanguage.Spanish => "Buscar en la sesión SSH activa (Ctrl+F)",
                _ => "Find in active SSH session (Ctrl+F)"
            };
        ToolbarSaveBtn.Content = L10n.T("File_Save");
        ToolbarNewConnBtn.Content = "+ " + L10n.T("Edit_NewConn") + " ▾";
        ToolbarNewFolderBtn.Content = "+ " + L10n.T("Edit_NewFolder");
        ToolbarSettingsBtn.Content = "⚙ " + L10n.T("Edit_Settings").TrimEnd('.');
        if (ToolbarSessionLogBtn is not null) ToolbarSessionLogBtn.Content = "📄 " + L10n.T("Toolbar_SessionLog") + " ▾";
        if (SessionLogTimestampsMenuItem is not null) SessionLogTimestampsMenuItem.Header = L10n.T("SessionLog_Timestamps");
        if (SessionLogMaskSecretsMenuItem is not null) SessionLogMaskSecretsMenuItem.Header = L10n.T("SessionLog_MaskSecrets");
        if (SessionLogRevealMenuItem is not null) SessionLogRevealMenuItem.Header = L10n.T("SessionLog_Reveal");
        RefreshConnectionStatusBar();
        ToolbarConnectBtn.Content = "▶ " + L10n.T("Edit_Connect");

        CtxConnect.Header = "▶  " + L10n.T("Edit_Connect");
        CtxNewConn.Header = "➕  " + L10n.T("Edit_NewConn");
        CtxNewFolder.Header = "📁  " + L10n.T("Edit_NewFolder");
        CtxSettings.Header = "⚙  " + L10n.T("Edit_Settings");
        CtxDuplicate.Header = "📋  " + L10n.T("Edit_Duplicate");
        CtxMoveUp.Header = "⬆  " + L10n.T("Edit_MoveUp");
        CtxMoveDown.Header = "⬇  " + L10n.T("Edit_MoveDown");
        CtxDelete.Header = "🗑  " + L10n.T("Edit_Delete");

        SearchBox.PlaceholderText = "🔍 " + L10n.T("Search_Placeholder");
        EmptySubtitleText.Text = L10n.T("Empty_Subtitle");
        EmptyNewConnBtn.Content = "+ " + L10n.T("Edit_NewConn");
        EmptyOpenBtn.Content = L10n.T("Empty_OpenBtn");
        ToolbarOpenBtn.Content = "📂 " + L10n.T("Toolbar_Open");
        ToolbarImportBtn.Content = "📥 " + L10n.T("Toolbar_Import");
        StatusText.Text = L10n.T("Status_Ready");
    }

    private void SetLanguageEn_Click(object sender, RoutedEventArgs e) => L10n.SetLanguage(AppLanguage.English);
    private void SetLanguagePl_Click(object sender, RoutedEventArgs e) => L10n.SetLanguage(AppLanguage.Polish);
    private void SetLanguageDe_Click(object sender, RoutedEventArgs e) => L10n.SetLanguage(AppLanguage.German);
    private void SetLanguageFr_Click(object sender, RoutedEventArgs e) => L10n.SetLanguage(AppLanguage.French);
    private void SetLanguageEs_Click(object sender, RoutedEventArgs e) => L10n.SetLanguage(AppLanguage.Spanish);

    private static IEnumerable<MRNGNode> EnumerateDescendants(MRNGNode root)
    {
        foreach (var child in root.Children)
        {
            yield return child;
            foreach (var sub in EnumerateDescendants(child))
                yield return sub;
        }
    }

    private void ConnectionTree_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        DependencyObject? source = e.OriginalSource as DependencyObject;
        while (source is not null && source is not TreeViewItem)
            source = System.Windows.Media.VisualTreeHelper.GetParent(source);

        if (source is TreeViewItem tvi)
        {
            tvi.IsSelected = true;
            tvi.Focus();
        }
    }

    private void ConnectionTree_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = ConnectionsTree.ContextMenu;
        if (menu is null) return;
        menu.Items.Clear();

        var selectedNode = (ConnectionsTree.SelectedItem as TreeViewItem)?.Tag as MRNGNode;

        if (selectedNode is null)
        {
            var newConnRoot = new MenuItem { Header = L10n.T("Ctx_NewConnHere") };
            foreach (string proto in new[] { "RDP", "SSH2", "SSH1", "Telnet", "HTTP", "HTTPS", "VNC" })
            {
                string p = proto;
                var pItem = new MenuItem { Header = p };
                pItem.Click += (_, _) => CreateNodeInside(null, isContainer: false, protocol: p);
                newConnRoot.Items.Add(pItem);
            }
            menu.Items.Add(newConnRoot);

            var newFolderRoot = new MenuItem { Header = L10n.T("Ctx_NewFolderHere") };
            newFolderRoot.Click += (_, _) => CreateNodeInside(null, isContainer: true, protocol: "RDP");
            menu.Items.Add(newFolderRoot);
            return;
        }

        // 1. Edit...
        var editItem = new MenuItem { Header = L10n.T("Ctx_Edit"), InputGestureText = "Alt+Enter" };
        editItem.Click += (_, _) => EditSelected_Click(this, new RoutedEventArgs());
        menu.Items.Add(editItem);

        menu.Items.Add(new Separator());

        // 2. Connect
        var connectItem = new MenuItem
        {
            Header = selectedNode.IsContainer ? L10n.T("Ctx_ConnectAll") : L10n.T("Ctx_Connect")
        };
        connectItem.Click += (_, _) =>
        {
            if (selectedNode.IsContainer)
            {
                foreach (var child in EnumerateDescendants(selectedNode).Where(c => !c.IsContainer))
                    OpenSessionTab(child);
            }
            else
            {
                OpenSessionTab(selectedNode);
            }
        };
        menu.Items.Add(connectItem);
        if (!selectedNode.IsContainer)
        {
            var connectSplitItem = new MenuItem
            {
                Header = L10n.CurrentLanguage == AppLanguage.Polish ? "Połącz w drugim panelu (obok)" : "Connect in Split Pane"
            };
            connectSplitItem.Click += (_, _) =>
            {
                if (_splitMode == SplitOrientationMode.None)
                    SetSplitMode(SplitOrientationMode.Vertical);
                _activePaneIndex = 2;
                connectItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            };
            menu.Items.Add(connectSplitItem);
        }

        // 3. Transfer files (SFTP)
        var sftpItem = new MenuItem
        {
            Header = L10n.T("Ctx_Sftp"),
            IsEnabled = !selectedNode.IsContainer
        };
        sftpItem.Click += (_, _) => LaunchSftpForNode(selectedNode);
        menu.Items.Add(sftpItem);

        // 4. External tools > (loaded dynamically from AppSettingsStore.Current.ExternalTools with macro expansion)
        var extToolsItem = new MenuItem
        {
            Header = L10n.T("Ctx_ExtTools"),
            IsEnabled = !selectedNode.IsContainer
        };
        if (!selectedNode.IsContainer)
        {
            foreach (var tool in GhostSocket.App.Services.AppSettingsStore.Current.ExternalTools)
            {
                var capturedTool = tool;
                var tItem = new MenuItem { Header = capturedTool.Name };
                tItem.Click += (_, _) => LaunchConfiguredExternalTool(selectedNode, capturedTool.Command);
                extToolsItem.Items.Add(tItem);
            }
        }
        menu.Items.Add(extToolsItem);

        menu.Items.Add(new Separator());

        // 5. Move to >
        var moveToItem = new MenuItem { Header = L10n.T("Ctx_MoveTo") };
        PopulateFolderTargets(moveToItem, selectedNode, isCopy: false);
        menu.Items.Add(moveToItem);

        // 6. Copy to >
        var copyToItem = new MenuItem { Header = L10n.T("Ctx_CopyTo") };
        PopulateFolderTargets(copyToItem, selectedNode, isCopy: true);
        menu.Items.Add(copyToItem);

        menu.Items.Add(new Separator());

        // 7. New connection here >
        MRNGNode? targetContainer = selectedNode.IsContainer ? selectedNode : selectedNode.Parent;
        var newConnHereItem = new MenuItem { Header = L10n.T("Ctx_NewConnHere") };
        foreach (string proto in new[] { "RDP", "SSH2", "SSH1", "Telnet", "HTTP", "HTTPS", "VNC" })
        {
            string p = proto;
            var protoItem = new MenuItem { Header = p };
            protoItem.Click += (_, _) => CreateNodeInside(targetContainer, isContainer: false, protocol: p);
            newConnHereItem.Items.Add(protoItem);
        }
        menu.Items.Add(newConnHereItem);

        // 8. New folder here
        var newFolderHereItem = new MenuItem { Header = L10n.T("Ctx_NewFolderHere") };
        newFolderHereItem.Click += (_, _) => CreateNodeInside(targetContainer, isContainer: true, protocol: "RDP");
        menu.Items.Add(newFolderHereItem);

        // 9. Duplicate
        var dupItem = new MenuItem { Header = L10n.T("Ctx_Duplicate") };
        dupItem.Click += (_, _) => DuplicateSelected_Click(this, new RoutedEventArgs());
        menu.Items.Add(dupItem);

        menu.Items.Add(new Separator());

        // 10. Delete
        var delItem = new MenuItem { Header = L10n.T("Ctx_Delete") };
        delItem.Click += (_, _) => DeleteSelected_Click(this, new RoutedEventArgs());
        menu.Items.Add(delItem);
    }

    private void LaunchConfiguredExternalTool(MRNGNode node, string commandTemplate)
    {
        if (MacroExpander.ContainsPasswordMacro(commandTemplate))
        {
            DarkDialogWindow.Show(
                this,
                "Blocked Macro",
                "The %Password% macro is blocked in external tools for security reasons. Remove %Password% from this tool command.");
            return;
        }

                string expanded = MacroExpander.SubstituteMacros(commandTemplate, node).Trim();
        if (string.IsNullOrWhiteSpace(expanded)) return;

        // Block shell metacharacters to prevent command injection when launching external tools.
        if (expanded.IndexOfAny(new[] { '&', '|', ';', '`', '$', '^', '<', '>', '\r', '\n' }) >= 0)
        {
            DarkDialogWindow.Show(
                this,
                "Blocked Command",
                "The expanded external tool command contains unsafe shell metacharacters and was blocked.");
            return;
        }

        string exe;
        string args;
        if (expanded.StartsWith('"'))
        {
            int endQuote = expanded.IndexOf('"', 1);
            if (endQuote <= 1) return;
            exe = expanded.Substring(1, endQuote - 1);
            args = expanded.Substring(endQuote + 1).TrimStart();
        }
        else
        {
            int firstSpace = expanded.IndexOf(' ');
            exe = firstSpace < 0 ? expanded : expanded.Substring(0, firstSpace);
            args = firstSpace < 0 ? string.Empty : expanded.Substring(firstSpace + 1).TrimStart();
        }

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            UseShellExecute = false
        };
        psi.Environment.Clear();
        foreach (var kv in MacroExpander.SanitizedEnvironment())
            psi.Environment[kv.Key] = kv.Value;

        Process.Start(psi);
    }

    private void AppSettings_Click(object sender, RoutedEventArgs e)
    {
        var win = new AppSettingsWindow(!string.IsNullOrEmpty(_xmlPassword)) { Owner = this };
        if (win.ShowDialog() == true && win.LanguageChanged)
        {
            ApplyLocalization();
            if (IsLoaded) EnforceToolbarMinimumWidth();
        }
    }

    private void PopulateFolderTargets(MenuItem parentMenu, MRNGNode subjectNode, bool isCopy)
    {
        if (_document is null) return;

        string topLabel = isCopy
            ? (L10n.CurrentLanguage == AppLanguage.Polish ? "Kopiuj na najwyższy poziom" : "Copy to top level")
            : (L10n.CurrentLanguage == AppLanguage.Polish ? "Przenieś na najwyższy poziom" : "Move to top level");

        var rootTarget = new MenuItem { Header = topLabel };
        rootTarget.Click += (_, _) => MoveOrCopyNode(subjectNode, null, isCopy);
        parentMenu.Items.Add(rootTarget);

        var excludedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { subjectNode.Id };
        if (!isCopy && subjectNode.IsContainer)
        {
            foreach (var desc in EnumerateDescendants(subjectNode))
                excludedIds.Add(desc.Id);
        }

        var topFolders = _document.AllNodes().Where(n => n.Parent is null)
            .Where(n => n.IsContainer && !excludedIds.Contains(n.Id))
            .ToList();

        if (topFolders.Count > 0)
            parentMenu.Items.Add(new Separator());

        foreach (var folder in topFolders)
        {
            parentMenu.Items.Add(BuildCascadingFolderMenuItem(folder, subjectNode, isCopy, excludedIds));
        }
    }

    private MenuItem BuildCascadingFolderMenuItem(MRNGNode folder, MRNGNode subjectNode, bool isCopy, HashSet<string> excludedIds)
    {
        var folderMenu = new MenuItem
        {
            Header = folder.Name,
            Icon = new System.Windows.Controls.Image
            {
                Source = NodeIconCatalog.ResolveImage(folder),
                Width = 15,
                Height = 15
            }
        };

        string hereLabel = isCopy
            ? (L10n.CurrentLanguage == AppLanguage.Polish ? "Kopiuj tutaj" : "Copy here")
            : (L10n.CurrentLanguage == AppLanguage.Polish ? "Przenieś tutaj" : "Move here");

        var hereItem = new MenuItem { Header = hereLabel, FontWeight = FontWeights.SemiBold };
        hereItem.Click += (_, _) => MoveOrCopyNode(subjectNode, folder, isCopy);
        folderMenu.Items.Add(hereItem);

        var childFolders = folder.Children
            .Where(c => c.IsContainer && !excludedIds.Contains(c.Id))
            .ToList();

        if (childFolders.Count > 0)
        {
            folderMenu.Items.Add(new Separator());
            foreach (var sub in childFolders)
            {
                folderMenu.Items.Add(BuildCascadingFolderMenuItem(sub, subjectNode, isCopy, excludedIds));
            }
        }

        return folderMenu;
    }

    private void MoveOrCopyNode(MRNGNode source, MRNGNode? targetFolder, bool isCopy)
    {
        if (_document is null) return;

        MRNGNode nodeToInsert = isCopy
            ? CloneNodeRecursive(source, $"{source.Name} (Copy)")
            : source;

        if (!isCopy)
        {
            if (source.Parent is not null) source.Parent.Children.Remove(source); else _document.Roots.Remove(source);
        }

        if (targetFolder is not null) targetFolder.AddChild(nodeToInsert); else _document.Roots.Add(nodeToInsert);

        _isDirty = true;
        RebuildTree(nodeToInsert.Id);
    }

    private MRNGNode CloneNodeRecursive(MRNGNode src, string overrideName)
    {
        string newId = Guid.NewGuid().ToString("D").ToLowerInvariant();
        var attrs = new Dictionary<string, string>(src.Attributes, StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = overrideName,
            ["Id"] = newId
        };
        var clone = new MRNGNode(newId, overrideName, src.IsContainer, attrs);
        foreach (var child in src.Children)
        {
            var childClone = CloneNodeRecursive(child, child.Name);
            clone.AddChild(childClone);
        }
        return clone;
    }

    private void CreateNodeInside(MRNGNode? container, bool isContainer, string protocol)
    {
        if (_document is null) return;

        string id = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string name = isContainer ? "New Folder" : $"New {protocol} Host";
        int port = MRNGNode.DefaultPort(protocol) ?? 3389;
        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = name,
            ["Type"] = isContainer ? "Container" : "Connection",
            ["Id"] = id,
            ["Protocol"] = protocol,
            ["Port"] = port.ToString(),
            ["Hostname"] = "",
            ["Panel"] = "General"
        };

        var newNode = new MRNGNode(id, name, isContainer, attrs);
        if (container is not null) container.AddChild(newNode); else _document.Roots.Add(newNode);

        _isDirty = true;
        RebuildTree(id);
        EditSelected_Click(this, new RoutedEventArgs());
    }

    private static int GetNodePort(MRNGNode node)
    {
        string? raw = node.Resolved("Port", "InheritPort");
        if (int.TryParse(raw, out int p) && p > 0) return p;
        return MRNGNode.DefaultPort(node.ProtocolType) ?? 22;
    }

    private static string GetNodeUsername(MRNGNode node)
    {
        var vaultCred = node.ResolvedVaultCredential;
        if (vaultCred is not null && !string.IsNullOrWhiteSpace(vaultCred.Username))
            return vaultCred.Username;
        return node.Resolved("Username", "InheritUsername") ?? "";
    }

    private void LaunchSftpForNode(MRNGNode node)
    {
        if (string.IsNullOrWhiteSpace(node.Hostname)) return;
        string user = GetNodeUsername(node);
        string userPrefix = string.IsNullOrWhiteSpace(user) ? "" : $"{user}@";
        int port = GetNodePort(node);

        string[] winScpCandidates =
        [
            @"C:\Program Files (x86)\WinSCP\WinSCP.exe",
            @"C:\Program Files\WinSCP\WinSCP.exe",
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\WinSCP\WinSCP.exe")
        ];

        string safeHost = node.Hostname.Trim();
        if (safeHost.StartsWith('-') || safeHost.IndexOfAny(new[] { ' ', '&', '|', ';', '`', '$', '^', '"', '\r', '\n', (char)39 }) >= 0)
        {
            DarkDialogWindow.Show(this, L10n.CurrentLanguage == AppLanguage.Polish ? "Nieprawidłowy host" : "Invalid Host", L10n.CurrentLanguage == AppLanguage.Polish ? "Nazwa hosta zawiera niedozwolone znaki." : "Hostname contains unsafe characters.");
            return;
        }

        string? winScp = winScpCandidates.FirstOrDefault(System.IO.File.Exists);
        if (winScp is not null)
        {
            string url = $"sftp://{userPrefix}{safeHost}:{port}/";
            var winScpPsi = new System.Diagnostics.ProcessStartInfo(winScp) { UseShellExecute = false };
            winScpPsi.ArgumentList.Add(url);
            System.Diagnostics.Process.Start(winScpPsi);
            return;
        }

        var sftpPsi = new System.Diagnostics.ProcessStartInfo("sftp") { UseShellExecute = false };
        sftpPsi.ArgumentList.Add("-P");
        sftpPsi.ArgumentList.Add(port.ToString());
        sftpPsi.ArgumentList.Add("--");
        sftpPsi.ArgumentList.Add($"{userPrefix}{safeHost}");
        System.Diagnostics.Process.Start(sftpPsi);
    }

    private void LaunchExternalCli(MRNGNode node, string tool)
    {
        if (string.IsNullOrWhiteSpace(node.Hostname)) return;
        string user = GetNodeUsername(node);
        string userPrefix = string.IsNullOrWhiteSpace(user) ? "" : $"{user}@";
        int port = GetNodePort(node);

        string safeHost = node.Hostname.Trim();
        if (safeHost.StartsWith('-') || safeHost.IndexOfAny(new[] { ' ', '&', '|', ';', '`', '$', '^', '"', '\r', '\n', (char)39 }) >= 0)
        {
            DarkDialogWindow.Show(this, L10n.CurrentLanguage == AppLanguage.Polish ? "Nieprawidłowy host" : "Invalid Host", L10n.CurrentLanguage == AppLanguage.Polish ? "Nazwa hosta zawiera niedozwolone znaki." : "Hostname contains unsafe characters.");
            return;
        }

        var cliPsi = new System.Diagnostics.ProcessStartInfo(tool) { UseShellExecute = false };
        cliPsi.ArgumentList.Add("-p");
        cliPsi.ArgumentList.Add(port.ToString());
        cliPsi.ArgumentList.Add("--");
        cliPsi.ArgumentList.Add($"{userPrefix}{safeHost}");
        System.Diagnostics.Process.Start(cliPsi);
    }

    private static void LaunchExternalDiagnostic(MRNGNode node, string command)
    {
        if (string.IsNullOrWhiteSpace(node.Hostname)) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/k {command}",
            UseShellExecute = true
        });
    }

    private void EnforceToolbarMinimumWidth()
    {
        ToolbarDock.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double requiredToolbarWidth = ToolbarDock.DesiredSize.Width + 48;
        MinWidth = Math.Max(980, requiredToolbarWidth);
        if (Width < MinWidth)
            Width = Math.Min(SystemParameters.WorkArea.Width * 0.92, MinWidth);
    }

    private void LoadDefaultOrSampleTree()
    {
        string defaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GhostSocket",
            "confCons.xml");

        if (File.Exists(defaultPath))
        {
            TryOpenFile(defaultPath);
            return;
        }

        var lab = MRNGNode.MakeContainer("Network Infrastructure");
        var sw1 = MRNGNode.MakeConnection("Core-Switch-SSH", "SSH2", "192.168.1.1");
        var jump = MRNGNode.MakeConnection("Bastion-Linux", "SSH2", "10.0.0.10");
        var rdp1 = MRNGNode.MakeConnection("Management-Jump-RDP", "RDP", "10.0.0.20");
        lab.AddChild(jump);
        lab.AddChild(sw1);
        lab.AddChild(rdp1);

        _document = new ConfCons(
            kdfIterations: 1000,
            fullFileEncryption: false,
            @protected: MRNGCrypto.MakeProtected(MRNGCrypto.DefaultPassword, 1000) ?? "",
            confVersion: "2.8",
            roots: [lab]);

        _currentFilePath = defaultPath;
        UpdateActiveFileLabels();
        var ver = GhostSocket.App.Services.GitHubUpdateChecker.GetCurrentVersionString();
        Title = $"GhostSocket v{ver}";
        if (AppTitleBar is not null)
            AppTitleBar.Title = $"GhostSocket v{ver}";
        _ = CheckForAppUpdatesAsync(showIfUpToDate: false);
        RebuildTree();
    }

    private void UpdateActiveFileLabels()
    {
        if (string.IsNullOrEmpty(_currentFilePath))
        {
            ActiveFileTitle.Text = "untitled.xml";
            ActiveFilePathSub.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => "Niezapisany", AppLanguage.German => "Nicht gespeichert", AppLanguage.French => "Non enregistré", AppLanguage.Spanish => "Sin guardar", _ => "Unsaved" };
        }
        else
        {
            ActiveFileTitle.Text = Path.GetFileName(_currentFilePath);
            ActiveFilePathSub.Text = _currentFilePath;
        }
    }

    private void TryOpenFile(string path)
    {
        string password = MRNGCrypto.DefaultPassword;
        while (true)
        {
            try
            {
                var doc = ConfConsParser.ParseFile(path, password);
                if (!string.IsNullOrEmpty(doc.Protected) && !MRNGCrypto.PasswordIsCorrect(doc.Protected, password, doc.KdfIterations))
                    throw new ConfConsPasswordRequiredException(doc.Protected, doc.KdfIterations);

                _document = doc;
                _currentFilePath = path;
                _xmlPassword = password;
                _isDirty = false;
                UpdateActiveFileLabels();
                RebuildTree();
                StatusText.Text = $"{L10n.T("Status_Loaded")}: {path} ({doc.AllNodes().Count(n => !n.IsContainer)} {L10n.T("Status_Connections")})";
                RightStatusText.Text = $"XML Schema {doc.ConfVersion} • KDF {doc.KdfIterations}";
                return;
            }
            catch (ConfConsPasswordRequiredException)
            {
                var prompt = new PasswordPromptWindow(
                    L10n.T("Pass_Title"),
                    $"{L10n.T("Pass_FilePrompt")} \"{Path.GetFileName(path)}\"")
                {
                    Owner = this
                };
                if (prompt.ShowDialog() != true || string.IsNullOrEmpty(prompt.EnteredPassword)) return;
                password = prompt.EnteredPassword;
            }
            catch (Exception ex)
            {
                DarkDialogWindow.Show(this, L10n.CurrentLanguage switch { AppLanguage.Polish => "Błąd otwierania", AppLanguage.German => "Fehler beim Öffnen", AppLanguage.French => "Erreur d'ouverture", AppLanguage.Spanish => "Error al abrir", _ => "Open Error" }, L10n.CurrentLanguage switch { AppLanguage.Polish => $"Nie udało się otworzyć pliku:\n{ex.Message}", AppLanguage.German => $"Datei konnte nicht geöffnet werden:\n{ex.Message}", AppLanguage.French => $"Échec de l'ouverture du fichier :\n{ex.Message}", AppLanguage.Spanish => $"No se pudo abrir el archivo:\n{ex.Message}", _ => $"Failed to open file:\n{ex.Message}" });
                return;
            }
        }
    }

        private static void SaveTreeExpandedState(ItemCollection items)
    {
        foreach (var obj in items)
        {
            if (obj is TreeViewItem tvi)
            {
                if (tvi.Tag is MRNGNode n && n.IsContainer)
                    n.Attributes["Expanded"] = tvi.IsExpanded ? "true" : "false";
                SaveTreeExpandedState(tvi.Items);
            }
        }
    }

    private void RebuildTree(string? selectNodeId = null, bool? forceExpandAll = null)
    {
        string filter = SearchBox.Text.Trim();
        if (string.IsNullOrEmpty(filter) && forceExpandAll is null) SaveTreeExpandedState(ConnectionsTree.Items);

        ConnectionsTree.Items.Clear();

        TreeViewItem? toSelect = null;
        foreach (var root in _document.Roots)
        {
            var item = BuildTreeItem(root, filter, selectNodeId, forceExpandAll, ref toSelect);
            if (item is not null)
                ConnectionsTree.Items.Add(item);
        }

        if (toSelect is null && ConnectionsTree.Items.Count > 0)
            toSelect = ConnectionsTree.Items[0] as TreeViewItem;

        if (toSelect is not null)
            toSelect.IsSelected = true;

        Dispatcher.BeginInvoke(AutoFitSidebarToContent);
    }

    private TreeViewItem? BuildTreeItem(MRNGNode node, string filter, string? selectNodeId, bool? forceExpandAll, ref TreeViewItem? toSelect)
    {
        if (forceExpandAll.HasValue && node.IsContainer)
            node.SetAttribute("Expanded", forceExpandAll.Value ? "true" : "false");

        var childItems = new List<TreeViewItem>();
        foreach (var child in node.Children)
        {
            var built = BuildTreeItem(child, filter, selectNodeId, forceExpandAll, ref toSelect);
            if (built is not null) childItems.Add(built);
        }

        bool matchesSelf = string.IsNullOrEmpty(filter) ||
                           node.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                           node.Hostname.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                           node.Descr.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                           node.ProtocolType.Contains(filter, StringComparison.OrdinalIgnoreCase);

        if (!matchesSelf && childItems.Count == 0)
            return null;



        var headerPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
        var iconGrid = new Grid { Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        iconGrid.Children.Add(new System.Windows.Controls.Image { Source = NodeIconCatalog.ResolveImage(node), Width = 16, Height = 16 });
        if (!node.IsContainer)
        {
            var badge = CreateConnectedBadge();
            badge.Visibility = _activeNodeIds.Contains(node.Id) ? Visibility.Visible : Visibility.Collapsed;
            iconGrid.Children.Add(badge);
        }
        headerPanel.Children.Add(iconGrid);
        headerPanel.Children.Add(new TextBlock
        {
            Text = node.Name,
            Foreground = ThemeBrushes.Rgb(241, 245, 249),
            FontWeight = node.IsContainer ? FontWeights.SemiBold : FontWeights.Normal
        });

        if (!node.IsContainer && !string.IsNullOrEmpty(node.Hostname))
        {
            headerPanel.Children.Add(new TextBlock
            {
                Text = $"  ({node.Hostname})",
                Foreground = ThemeBrushes.Rgb(148, 163, 184),
                FontSize = 11.5
            });
        }

        var tvi = new TreeViewItem
        {
            Header = headerPanel,
            Tag = node,
            IsExpanded = !string.IsNullOrEmpty(filter) || node.Expanded
        };

        if (!string.IsNullOrEmpty(selectNodeId) && string.Equals(node.Id, selectNodeId, StringComparison.OrdinalIgnoreCase))
            toSelect = tvi;

        foreach (var ci in childItems)
            tvi.Items.Add(ci);

        return tvi;
    }

    private MRNGNode? SelectedNode => (ConnectionsTree.SelectedItem as TreeViewItem)?.Tag as MRNGNode;

    private void ConnectionsTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        DependencyObject? source = e.OriginalSource as DependencyObject;
        while (source is not null && source is not TreeViewItem)
            source = VisualTreeHelper.GetParent(source);

        if (source is TreeViewItem tvi)
        {
            tvi.Focus();
            tvi.IsSelected = true;
        }
    }

    private void ConnectionsTree_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (Keyboard.Modifiers == ModifierKeys.Alt)
                EditSelected_Click(sender, e);
            else
                ConnectSelected_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            DeleteSelected_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
        {
            DuplicateSelected_Click(sender, e);
            e.Handled = true;
        }
    }

    private bool ConfirmSshHostKey(HostKeyCheckResult check)
    {
        return Dispatcher.Invoke(() =>
        {
            bool isPl = GhostSocket.App.Services.L10n.CurrentLanguage == GhostSocket.App.Services.AppLanguage.Polish;

            if (check.Status == HostKeyTrustStatus.Changed)
            {
                string prev = check.ExistingRecord?.FingerprintSha256 ?? "(unknown)";
                var decision = CertificatePromptWindow.Show(
                    this,
                    isPl ? "Zmiana klucza hosta SSH" : "SSH Host Key Changed",
                    isPl ? "Wykryto zmianę klucza hosta SSH" : "SSH host key has changed",
                    isPl
                        ? "Klucz różni się od wcześniej zaufanego. Może to oznaczać odbudowę serwera lub próbę przechwycenia połączenia."
                        : "The host key differs from the previously trusted key. This may indicate a server rebuild or a man-in-the-middle attack.",
                    isWarning: true,
                    new List<(string, string, bool)>
                    {
                        ("Host", check.EndpointKey, false),
                        (isPl ? "Algorytm" : "Algorithm", check.PresentedAlgorithm, false),
                        (isPl ? "Poprzedni SHA-256" : "Previous SHA-256", prev, true),
                        (isPl ? "Nowy SHA-256" : "New SHA-256", check.PresentedFingerprintSha256, true)
                    });
                return decision != CertificateDecision.Reject;
            }

            var firstDecision = CertificatePromptWindow.Show(
                this,
                isPl ? "Weryfikacja klucza hosta SSH" : "Verify SSH Host Key",
                isPl ? "Nieznany klucz hosta SSH" : "Unknown SSH host key",
                isPl
                    ? "Tożsamość tego hosta nie została jeszcze zweryfikowana. Wybierz, jak chcesz kontynuować."
                    : "The identity of this host has not been verified yet. Choose how you want to continue.",
                isWarning: false,
                new List<(string, string, bool)>
                {
                    ("Host", check.EndpointKey, false),
                    (isPl ? "Algorytm" : "Algorithm", check.PresentedAlgorithm, false),
                    ("SHA-256", check.PresentedFingerprintSha256, true)
                });
            return firstDecision != CertificateDecision.Reject;
        });
    }

    private string DecryptNodePassword(MRNGNode node)
    {
        if (!string.IsNullOrWhiteSpace(node.CredentialId))
            return node.ResolvedVaultCredential?.Password ?? "";

        string enc = node.EncryptedPassword;
        if (string.IsNullOrEmpty(enc)) return "";
        return MRNGCrypto.Decrypt(enc, _xmlPassword, _document.KdfIterations) ?? "";
    }

    private void ConnectionsTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SelectedNode is { IsContainer: false } node)
        {
            OpenSessionTab(node);
            e.Handled = true;
        }
    }

    private void ConnectSelected_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNode is { IsContainer: false } node)
            OpenSessionTab(node);
    }

    private void OpenSessionTab(MRNGNode node)
    {
        _activeNodeIds.Add(node.Id);
        UpdateTreeConnectedBadges();
        RefreshPanelTabBar(); // OpenSessionTab
        if (string.IsNullOrWhiteSpace(node.Hostname))
        {
            DarkDialogWindow.Show(this, L10n.CurrentLanguage == AppLanguage.Polish ? "Brak nazwy hosta" : "Missing Hostname", L10n.CurrentLanguage == AppLanguage.Polish ? $"Połączenie \"{node.Name}\" nie ma skonfigurowanego hosta." : $"Connection \"{node.Name}\" does not have a hostname configured.");
            return;
        }

        string password = DecryptNodePassword(node);
        var lookup = _document.AllNodes().ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);

        FrameworkElement sessionContent;
        Action? cleanupAction = null;

        switch (node.ProtocolType)
        {
            case "RDP":
            {
                string gwPass = node.GatewayUseConnectionCredentials == "Yes"
                    ? password
                    : (MRNGCrypto.Decrypt(node.GatewayEncryptedPassword, _xmlPassword, _document.KdfIterations) ?? "");

                var spec = RDPSessionSpec.Resolve(node, password, gwPass);
                var rdpHost = new FreeRdpSessionView(node, spec);
                rdpHost.StatusChanged += msg => Dispatcher.Invoke(() => StatusText.Text = msg);
                rdpHost.SessionDisconnected += msg => Dispatcher.Invoke(() => StatusText.Text = msg);
                sessionContent = rdpHost;
                cleanupAction = () => rdpHost.Dispose();
                break;
            }

            case "SSH1":
            case "SSH2":
            {
                var hops = ConnectionHopResolver.HopsFor(
                    node,
                    id => lookup.GetValueOrDefault(id),
                    hopNode => DecryptNodePassword(hopNode));

                var sshClient = new SshSessionClient(
                    node.Hostname,
                    node.Port,
                    node.Username,
                    password,
                    hops,
                    privateKeyPath: node.SshKeyPath,
                    knownHosts: SshKnownHostsStore.Shared,
                    confirmHostKey: ConfirmSshHostKey);
                var termView = new TerminalSessionView(sshClient);
                sessionContent = termView;
                cleanupAction = () => termView.Dispose();
                break;
            }

            case "Telnet":
            {
                var telnetClient = new TelnetSessionClient(node.Hostname, node.Port);
                var termView = new TerminalSessionView(telnetClient);
                sessionContent = termView;
                cleanupAction = () => termView.Dispose();
                break;
            }

            case "HTTP":
            case "HTTPS":
            {
                string url = node.Hostname.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? node.Hostname
                    : $"{node.ProtocolType.ToLowerInvariant()}://{node.Hostname}:{node.Port}";
                var webView = new WebView2 { Source = new Uri(url) };
                sessionContent = webView;
                cleanupAction = () => webView.Dispose();
                break;
            }

            default:
            {
                DarkDialogWindow.Show(this, L10n.CurrentLanguage == AppLanguage.Polish ? "Nieobsługiwany protokół" : "Unsupported Protocol", L10n.CurrentLanguage == AppLanguage.Polish ? $"Protokół {node.ProtocolType} nie jest jeszcze obsługiwany w kartach wbudowanych." : $"Protocol {node.ProtocolType} is not supported in embedded tabs yet.");
                return;
            }
        }

        var targetControl = ResolveTargetPaneForNode(node);

        var tabItem = new TabItem();
        var headerStack = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 3, 4, 3) };
        headerStack.Children.Add(new TextBlock
        {
            Text = $"{node.Name} ({node.ProtocolType})",
            Foreground = ThemeBrushes.Rgb(241, 245, 249),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        });

        Action closeTabAction = () =>
        {
            cleanupAction?.Invoke();
            var ownerTabControl = ItemsControl.ItemsControlFromItemContainer(tabItem) as System.Windows.Controls.TabControl ?? targetControl;
            ownerTabControl.Items.Remove(tabItem);
            if (ownerTabControl.Items.Count > 0 && ownerTabControl.SelectedIndex < 0)
            {
                ownerTabControl.SelectedIndex = 0;
            }
            else if (ownerTabControl.Items.Count == 0)
            {
                // When the last tab in a group is closed, make sure the active fallback TabControl selects a tab.
                if (targetControl.Items.Count > 0 && targetControl.SelectedIndex < 0)
                    targetControl.SelectedIndex = 0;
            }
            _activeNodeIds.Remove(node.Id);
            UpdateTreeConnectedBadges();
            RefreshPanelTabBar();

            if (SessionsTabControl.Items.Count == 0 && SessionsTabControl2.Items.Count > 0)
            {
                var remaining = SessionsTabControl2.Items.Cast<TabItem>().ToList();
                foreach (var rem in remaining)
                {
                    SessionsTabControl2.Items.Remove(rem);
                    SessionsTabControl.Items.Add(rem);
                }
                SessionsTabControl.SelectedIndex = 0;
            }

            if (SessionsTabControl2.Items.Count == 0 && _splitMode != SplitOrientationMode.None)
            {
                SetSplitMode(SplitOrientationMode.None);
            }

            RefreshPanelTabBar();
            if (SessionsTabControl.Items.Count == 0 && SessionsTabControl2.Items.Count == 0)
            {
                SessionsSplitGrid.Visibility = Visibility.Collapsed;
                EmptyStatePanel.Visibility = Visibility.Visible;
            }
        };

        var closeBtn = new Button
        {
            Content = "✕",
            FontSize = 11,
            Foreground = ThemeBrushes.Rgb(148, 163, 184),
            Padding = new Thickness(6, 2, 6, 2),
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        closeBtn.Click += (_, _) => closeTabAction();
        headerStack.Children.Add(closeBtn);

        // Menu kontekstowe karty: pełny układ SSH / RDP zgodny z macOS
        var tabMenu = new ContextMenu();
        bool isPl = L10n.CurrentLanguage == AppLanguage.Polish;
        bool isRdpSession = string.Equals(node.ProtocolType, "RDP", StringComparison.OrdinalIgnoreCase);

        void AddSessionAction(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            tabMenu.Items.Add(item);
        }

        AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => "Połącz ponownie", AppLanguage.German => "Erneut verbinden", AppLanguage.French => "Reconnecter", AppLanguage.Spanish => "Reconectar", _ => "Reconnect" }, () =>
        {
            closeTabAction();
            OpenSessionTab(node);
        });

        AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => "Nowa sesja", AppLanguage.German => "Neue Sitzung", AppLanguage.French => "Nouvelle session", AppLanguage.Spanish => "Nueva sesión", _ => "New Session" }, () => OpenSessionTab(node));

        AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => "Rozłącz", AppLanguage.German => "Trennen", AppLanguage.French => "Déconnecter", AppLanguage.Spanish => "Desconectar", _ => "Disconnect" }, () => cleanupAction?.Invoke());

        if (isRdpSession)
        {
            AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => "Wyślij Ctrl+Alt+Del", AppLanguage.German => "Ctrl+Alt+Entf senden", AppLanguage.French => "Envoyer Ctrl+Alt+Suppr", AppLanguage.Spanish => "Enviar Ctrl+Alt+Supr", _ => "Send Ctrl+Alt+Del" }, () =>
            {
                if (tabItem.Content is not null)
                {
                    var sendCad = tabItem.Content.GetType().GetMethod("SendCtrlAltDel", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    sendCad?.Invoke(tabItem.Content, null);
                }
            });

            AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => "Informacje o połączeniu", AppLanguage.German => "Verbindungsinfo", AppLanguage.French => "Infos de connexion", AppLanguage.Spanish => "Info de conexión", _ => "Connection Info" }, () =>
            {
                if (tabItem.Content is not null)
                {
                    var showInfo = tabItem.Content.GetType().GetMethod("ShowConnectionInfo", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    showInfo?.Invoke(tabItem.Content, null);
                }
            });
        }

        tabMenu.Items.Add(new Separator());

        AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => "Pokaż na liście", AppLanguage.German => "In Seitenleiste zeigen", AppLanguage.French => "Afficher dans la barre latérale", AppLanguage.Spanish => "Mostrar en barra lateral", _ => "Show in Sidebar" }, () =>
        {
            RebuildTree(selectNodeId: node.Id);
        });

        AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => isRdpSession ? "Edytuj połączenie..." : "Edytuj połączenie", AppLanguage.German => isRdpSession ? "Verbindung bearbeiten..." : "Verbindung bearbeiten", AppLanguage.French => isRdpSession ? "Modifier la connexion..." : "Modifier la connexion", AppLanguage.Spanish => isRdpSession ? "Editar conexión..." : "Editar conexión", _ => isRdpSession ? "Edit Connection..." : "Edit Connection" }, () =>
        {
            var editor = new NodeEditorWindow(node, _document.AllNodes(), _xmlPassword, _document.KdfIterations) { Owner = this };
            if (editor.ShowDialog() == true)
            {
                _isDirty = true;
                RebuildTree(selectNodeId: node.Id);
            }
        });

        AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => "Zmień nazwę karty...", AppLanguage.German => "Tab umbenennen...", AppLanguage.French => "Renommer l'onglet...", AppLanguage.Spanish => "Renombrar pestaña...", _ => "Rename tab..." }, () =>
        {
            var titleBlock = headerStack.Children.OfType<TextBlock>().FirstOrDefault();
            var dlg = new Window
            {
                Title = "Rename tab",
                Width = 360,
                Height = 140,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = ThemeBrushes.Rgb(24, 26, 31)
            };
            var stack = new StackPanel { Margin = new Thickness(16) };
            var tb = new System.Windows.Controls.TextBox
            {
                Text = titleBlock?.Text ?? node.Name,
                Margin = new Thickness(0, 0, 0, 12)
            };
            var okBtn = new Button
            {
                Content = "OK",
                Width = 80,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                IsDefault = true
            };
            okBtn.Click += (_, _) =>
            {
                if (titleBlock is not null && !string.IsNullOrWhiteSpace(tb.Text))
                    titleBlock.Text = tb.Text.Trim();
                dlg.DialogResult = true;
            };
            stack.Children.Add(tb);
            stack.Children.Add(okBtn);
            dlg.Content = stack;
            tb.Focus();
            tb.SelectAll();
            dlg.ShowDialog();
        });

        AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => "Duplikuj kartę", AppLanguage.German => "Tab duplizieren", AppLanguage.French => "Dupliquer l'onglet", AppLanguage.Spanish => "Duplicar pestaña", _ => "Duplicate Tab" }, () => OpenSessionTab(node));

        AddSessionAction(L10n.CurrentLanguage switch { AppLanguage.Polish => "Kopiuj hasło", AppLanguage.German => "Passwort kopieren", AppLanguage.French => "Copier le mot de passe", AppLanguage.Spanish => "Copiar contraseña", _ => "Copy password" }, () =>
        {
            string pwd = DecryptNodePassword(node);
            if (!string.IsNullOrEmpty(pwd))
                System.Windows.Clipboard.SetText(pwd);
        });

        tabMenu.Items.Add(new Separator());

        var splitVertItem = new MenuItem { Header = isPl ? "Podziel w pionie (obok siebie)" : "Split Vertically (Side by Side)" };
        splitVertItem.Click += (_, _) => MoveTabToSplitPane(tabItem, SplitOrientationMode.Vertical);
        tabMenu.Items.Add(splitVertItem);

        var splitHorizItem = new MenuItem { Header = isPl ? "Podziel w poziomie (jedno pod drugim)" : "Split Horizontally (Top / Bottom)" };
        splitHorizItem.Click += (_, _) => MoveTabToSplitPane(tabItem, SplitOrientationMode.Horizontal);
        tabMenu.Items.Add(splitHorizItem);

        var moveOtherItem = new MenuItem { Header = isPl ? "Przenieś do drugiego panelu" : "Move to Other Pane" };
        moveOtherItem.Click += (_, _) => MoveTabBetweenPanes(tabItem);
        tabMenu.Items.Add(moveOtherItem);

        var unsplitItem = new MenuItem { Header = isPl ? "Połącz panele (Scal)" : "Merge Split Panes" };
        unsplitItem.Click += (_, _) => SetSplitMode(SplitOrientationMode.None);
        tabMenu.Items.Add(unsplitItem);

        tabMenu.Opened += (_, _) =>
        {
            bool isSplit = _splitMode != SplitOrientationMode.None;
            moveOtherItem.Visibility = isSplit ? Visibility.Visible : Visibility.Collapsed;
            unsplitItem.Visibility = isSplit ? Visibility.Visible : Visibility.Collapsed;
        };

        tabMenu.Items.Add(new Separator());

        var closeMenuItem = new MenuItem { Header = isPl ? "Zamknij kartę" : "Close Tab" };
        closeMenuItem.Click += (_, _) => closeTabAction();
        tabMenu.Items.Add(closeMenuItem);

        var nodePanel = (node.Panel ?? "").Trim();
        tabItem.Tag = nodePanel;
        _activeNodeIds.Add(node.Id);
        UpdateTreeConnectedBadges();
        if (!string.IsNullOrEmpty(nodePanel))
            tabItem.ToolTip = $"Panel: {nodePanel}";
        headerStack.ContextMenu = tabMenu;
        tabItem.Header = headerStack;
        tabItem.Content = sessionContent;

        EmptyStatePanel.Visibility = Visibility.Collapsed;
        SessionsSplitGrid.Visibility = Visibility.Visible;
        targetControl.Visibility = Visibility.Visible;
        targetControl.Items.Add(tabItem);
        _selectedPanel = string.IsNullOrEmpty(nodePanel) ? "Default" : nodePanel;
        RefreshPanelTabBar();
        targetControl.SelectedItem = tabItem;

        if (sessionContent is TerminalSessionView tv)
            Dispatcher.BeginInvoke(() => tv.FocusTerminal());

        StatusText.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => $"Otwarto sesję: {node.Name} ({node.Hostname})", AppLanguage.German => $"Sitzung geöffnet: {node.Name} ({node.Hostname})", AppLanguage.French => $"Session ouverte : {node.Name} ({node.Hostname})", AppLanguage.Spanish => $"Sesión abierta: {node.Name} ({node.Hostname})", _ => $"Opened session: {node.Name} ({node.Hostname})" };
    }

    private enum SplitOrientationMode { None, Vertical, Horizontal }
    private SplitOrientationMode _splitMode = SplitOrientationMode.None;
    private int _activePaneIndex = 1;

    private void Pane1_GotFocus(object sender, RoutedEventArgs e) => _activePaneIndex = 1;
    private void Pane2_GotFocus(object sender, RoutedEventArgs e) => _activePaneIndex = 2;

    private void SplitView_Click(object sender, RoutedEventArgs e)
    {
        var nextMode = _splitMode switch
        {
            SplitOrientationMode.None => SplitOrientationMode.Vertical,
            SplitOrientationMode.Vertical => SplitOrientationMode.Horizontal,
            _ => SplitOrientationMode.None
        };

        if (nextMode != SplitOrientationMode.None && SessionsTabControl2.Items.Count == 0 && SessionsTabControl.Items.Count > 1)
        {
            if (SessionsTabControl.SelectedItem is TabItem activeTab)
            {
                SessionsTabControl.Items.Remove(activeTab);
                SessionsTabControl2.Items.Add(activeTab);
                SessionsTabControl2.SelectedItem = activeTab;
            }
        }

        SetSplitMode(nextMode);
    }

    private void MoveTabToSplitPane(TabItem tab, SplitOrientationMode mode)
    {
        var currentOwner = ItemsControl.ItemsControlFromItemContainer(tab) as System.Windows.Controls.TabControl;
        if (currentOwner == SessionsTabControl)
        {
            SessionsTabControl.Items.Remove(tab);
            SessionsTabControl2.Items.Add(tab);
            SessionsTabControl2.SelectedItem = tab;
            _activePaneIndex = 2;
        }
        SetSplitMode(mode);
    }

    private System.Windows.Controls.TabControl ResolveTargetPaneForNode(MRNGNode node)
    {
        string panelName = (node.Panel ?? "").Trim();
        if (!string.IsNullOrEmpty(panelName))
        {
            bool inPane1 = SessionsTabControl.Items.Cast<TabItem>()
                .Any(t => string.Equals(t.Tag as string, panelName, StringComparison.OrdinalIgnoreCase));
            if (inPane1)
            {
                _activePaneIndex = 1;
                return SessionsTabControl;
            }

            bool inPane2 = SessionsTabControl2.Items.Cast<TabItem>()
                .Any(t => string.Equals(t.Tag as string, panelName, StringComparison.OrdinalIgnoreCase));
            if (inPane2)
            {
                if (_splitMode == SplitOrientationMode.None)
                    SetSplitMode(SplitOrientationMode.Vertical);
                _activePaneIndex = 2;
                return SessionsTabControl2;
            }


        }

        return (_splitMode != SplitOrientationMode.None && _activePaneIndex == 2)
            ? SessionsTabControl2
            : SessionsTabControl;
    }

    private void MoveTabBetweenPanes(TabItem tab)
    {
        var currentOwner = ItemsControl.ItemsControlFromItemContainer(tab) as System.Windows.Controls.TabControl;
        if (currentOwner == SessionsTabControl)
        {
            if (SessionsTabControl.Items.Count <= 1 && _splitMode == SplitOrientationMode.None)
                return; // Nie ma drugiej karty do podzialu

            if (_splitMode == SplitOrientationMode.None)
                SetSplitMode(SplitOrientationMode.Vertical);

            SessionsTabControl.Items.Remove(tab);
            SessionsTabControl2.Items.Add(tab);
            SessionsTabControl2.SelectedItem = tab;
            _activePaneIndex = 2;

            // Nie zostawiaj pustego lewego panelu
            if (SessionsTabControl.Items.Count == 0)
                SetSplitMode(SplitOrientationMode.None);
        }
        else if (currentOwner == SessionsTabControl2)
        {
            SessionsTabControl2.Items.Remove(tab);
            SessionsTabControl.Items.Add(tab);
            SessionsTabControl.SelectedItem = tab;
            _activePaneIndex = 1;
            if (SessionsTabControl2.Items.Count == 0)
                SetSplitMode(SplitOrientationMode.None);
        }
    }

    private void SetSplitMode(SplitOrientationMode mode)
    {
        _splitMode = mode;

        if (mode == SplitOrientationMode.None)
        {
            var pane2Tabs = SessionsTabControl2.Items.Cast<TabItem>().ToList();
            foreach (var t in pane2Tabs)
            {
                SessionsTabControl2.Items.Remove(t);
                SessionsTabControl.Items.Add(t);
            }
            if (pane2Tabs.Count > 0)
                SessionsTabControl.SelectedItem = pane2Tabs[^1];

            SessionsTabControl2.Visibility = Visibility.Collapsed;
            SessionsSplitSplitter.Visibility = Visibility.Collapsed;

            Pane1Col.Width = new GridLength(1, GridUnitType.Star);
            SplitterCol.Width = new GridLength(0);
            Pane2Col.Width = new GridLength(0);

            Pane1Row.Height = new GridLength(1, GridUnitType.Star);
            SplitterRow.Height = new GridLength(0);
            Pane2Row.Height = new GridLength(0);

            Grid.SetRow(SessionsTabControl2, 0);
            Grid.SetColumn(SessionsTabControl2, 2);
            _activePaneIndex = 1;
        }
        else if (mode == SplitOrientationMode.Vertical)
        {
            SessionsTabControl2.Visibility = Visibility.Visible;
            SessionsSplitSplitter.Visibility = Visibility.Visible;

            Pane1Col.Width = new GridLength(1, GridUnitType.Star);
            SplitterCol.Width = new GridLength(4);
            Pane2Col.Width = new GridLength(1, GridUnitType.Star);

            Pane1Row.Height = new GridLength(1, GridUnitType.Star);
            SplitterRow.Height = new GridLength(0);
            Pane2Row.Height = new GridLength(0);

            Grid.SetRow(SessionsSplitSplitter, 0);
            Grid.SetColumn(SessionsSplitSplitter, 1);
            SessionsSplitSplitter.Width = 4;
            SessionsSplitSplitter.Height = double.NaN;

            Grid.SetRow(SessionsTabControl2, 0);
            Grid.SetColumn(SessionsTabControl2, 2);
        }
        else // Horizontal
        {
            SessionsTabControl2.Visibility = Visibility.Visible;
            SessionsSplitSplitter.Visibility = Visibility.Visible;

            Pane1Col.Width = new GridLength(1, GridUnitType.Star);
            SplitterCol.Width = new GridLength(0);
            Pane2Col.Width = new GridLength(0);

            Pane1Row.Height = new GridLength(1, GridUnitType.Star);
            SplitterRow.Height = new GridLength(4);
            Pane2Row.Height = new GridLength(1, GridUnitType.Star);

            Grid.SetRow(SessionsSplitSplitter, 1);
            Grid.SetColumn(SessionsSplitSplitter, 0);
            SessionsSplitSplitter.Height = 4;
            SessionsSplitSplitter.Width = double.NaN;

            Grid.SetRow(SessionsTabControl2, 2);
            Grid.SetColumn(SessionsTabControl2, 0);
        }
    }

    private void SessionsTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SessionsTabControl.SelectedItem is TabItem { Content: TerminalSessionView tv })
            Dispatcher.BeginInvoke(() => tv.FocusTerminal());
    }

    private void SessionsTabControl2_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SessionsTabControl2.SelectedItem is TabItem { Content: TerminalSessionView tv })
            Dispatcher.BeginInvoke(() => tv.FocusTerminal());
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RebuildTree();

    private void NewDatabase_Click(object sender, RoutedEventArgs e)
    {
        _document = new ConfCons(
            kdfIterations: 1000,
            fullFileEncryption: false,
            @protected: MRNGCrypto.MakeProtected(MRNGCrypto.DefaultPassword, 1000) ?? "",
            confVersion: "2.8",
            roots: [MRNGNode.MakeContainer("New Folder")]);
        _currentFilePath = null;
        _xmlPassword = MRNGCrypto.DefaultPassword;
        _isDirty = true;
        UpdateActiveFileLabels();
        RebuildTree();
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "mRemoteNG Connection Files (*.xml)|*.xml|All Files (*.*)|*.*",
            Title = "Open Connection File"
        };
        if (dlg.ShowDialog() == true)
            TryOpenFile(dlg.FileName);
    }

    private void MergeXml_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "mRemoteNG Connection Files (*.xml)|*.xml",
            Title = "Merge Connections from XML"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var imported = ConfConsParser.ParseFile(dlg.FileName, MRNGCrypto.DefaultPassword);
            var folder = MRNGNode.MakeContainer(Path.GetFileNameWithoutExtension(dlg.FileName));
            foreach (var r in imported.Roots)
                folder.AddChild(r);
            _document.Roots.Add(folder);
            _isDirty = true;
            RebuildTree(folder.Id);
        }
        catch (Exception ex)
        {
            DarkDialogWindow.Show(this, L10n.CurrentLanguage switch { AppLanguage.Polish => "Błąd scalania", AppLanguage.German => "Zusammenführungsfehler", AppLanguage.French => "Erreur de fusion", AppLanguage.Spanish => "Error de fusión", _ => "Merge Error" }, L10n.CurrentLanguage switch { AppLanguage.Polish => $"Scalanie XML nie powiodło się:\n{ex.Message}", AppLanguage.German => $"XML-Zusammenführung fehlgeschlagen:\n{ex.Message}", AppLanguage.French => $"Échec de la fusion XML :\n{ex.Message}", AppLanguage.Spanish => $"Falló la fusión XML:\n{ex.Message}", _ => $"XML merge failed:\n{ex.Message}" });
        }
    }

    private void SaveFile_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentFilePath))
        {
            SaveFileAs_Click(sender, e);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_currentFilePath) ?? ".");
        BackupManager.CreateRollingBackup(_currentFilePath, AppSettingsStore.Current.BackupCopiesToKeep);

        if (string.IsNullOrEmpty(_document.Protected))
            _document.Protected = MRNGCrypto.MakeProtected(_xmlPassword, _document.KdfIterations) ?? "";

        string? xml = ConfConsSerializer.Serialize(_document, _xmlPassword);
        if (xml is null)
        {
            DarkDialogWindow.Show(this, L10n.CurrentLanguage switch { AppLanguage.Polish => "Błąd zapisu", AppLanguage.German => "Speicherfehler", AppLanguage.French => "Erreur d'enregistrement", AppLanguage.Spanish => "Error al guardar", _ => "Save Error" }, L10n.CurrentLanguage switch { AppLanguage.Polish => "Nie udało się zapisać dokumentu XML.", AppLanguage.German => "XML-Dokument konnte nicht serialisiert werden.", AppLanguage.French => "Impossible de sérialiser le document XML.", AppLanguage.Spanish => "No se pudo serializar el documento XML.", _ => "Failed to serialize XML document." });
            return;
        }

        File.WriteAllText(_currentFilePath, xml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _isDirty = false;
        UpdateActiveFileLabels();
        StatusText.Text = $"{L10n.T("Status_Saved")}: {_currentFilePath}";
    }

    private void SaveFileAs_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "mRemoteNG Connection File (*.xml)|*.xml",
            FileName = string.IsNullOrEmpty(_currentFilePath) ? "confCons.xml" : Path.GetFileName(_currentFilePath)
        };
        if (dlg.ShowDialog() != true) return;
        _currentFilePath = dlg.FileName;
        SaveFile_Click(sender, e);
    }

    private void ChangeXmlPassword_Click(object sender, RoutedEventArgs e)
    {
        var prompt = new PasswordPromptWindow(
            "XML Master Password",
            "Enter a new master password for the XML file (leave empty for default unencrypted mode):")
        {
            Owner = this
        };
        if (prompt.ShowDialog() != true) return;

        string newPass = string.IsNullOrEmpty(prompt.EnteredPassword) ? MRNGCrypto.DefaultPassword : prompt.EnteredPassword;
        foreach (var node in _document.AllNodes())
        {
            string enc = node.Attributes.GetValueOrDefault("Password") ?? "";
            if (!string.IsNullOrEmpty(enc))
            {
                string? plain = MRNGCrypto.Decrypt(enc, _xmlPassword, _document.KdfIterations);
                if (plain is not null)
                    node.SetAttribute("Password", MRNGCrypto.Encrypt(plain, newPass, _document.KdfIterations) ?? "");
            }
        }
        _xmlPassword = newPass;
        _document.Protected = MRNGCrypto.MakeProtected(_xmlPassword, _document.KdfIterations) ?? "";
        _isDirty = true;
        StatusText.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => "Zaktualizowano hasło szyfrowania XML (zapisz plik, aby zachować zmiany).", AppLanguage.German => "XML-Verschlüsselungspasswort aktualisiert (Datei speichern, um zu übernehmen).", AppLanguage.French => "Mot de passe de chiffrement XML mis à jour (enregistrez pour conserver).", AppLanguage.Spanish => "Contraseña de cifrado XML actualizada (guarda el archivo para aplicar).", _ => "Updated XML encryption password (save the file to persist changes)." };
    }

    private void ImportRoyalTS_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Royal TS / TSX Documents (*.rtsz)|*.rtsz|All Files (*.*)|*.*",
            Title = "Import Royal TS Document (.rtsz)"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var res = RoyalTSImporter.Load(dlg.FileName);
            var container = MRNGNode.MakeContainer(res.DocumentName);
            foreach (var r in res.Roots)
                container.AddChild(r);

            _document.Roots.Add(container);
            _isDirty = true;
            RebuildTree(container.Id);
            StatusText.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => $"Zaimportowano {res.Connections} połączeń z Royal TS ({res.DocumentName})", AppLanguage.German => $"{res.Connections} Verbindungen aus Royal TS importiert ({res.DocumentName})", AppLanguage.French => $"{res.Connections} connexions importées depuis Royal TS ({res.DocumentName})", AppLanguage.Spanish => $"Se importaron {res.Connections} conexiones de Royal TS ({res.DocumentName})", _ => $"Imported {res.Connections} connections from Royal TS ({res.DocumentName})" };
        }
        catch (Exception ex)
        {
            DarkDialogWindow.Show(this, L10n.CurrentLanguage switch { AppLanguage.Polish => "Błąd importu", AppLanguage.German => "Importfehler", AppLanguage.French => "Erreur d'importation", AppLanguage.Spanish => "Error de importación", _ => "Import Error" }, L10n.CurrentLanguage switch { AppLanguage.Polish => $"Import z Royal TS nie powiódł się:\n{ex.Message}", AppLanguage.German => $"Royal TS-Import fehlgeschlagen:\n{ex.Message}", AppLanguage.French => $"Échec de l'import Royal TS :\n{ex.Message}", AppLanguage.Spanish => $"Falló la importación de Royal TS:\n{ex.Message}", _ => $"Royal TS import failed:\n{ex.Message}" });
        }
    }

    private void NewConnection_Click(object sender, RoutedEventArgs e)
    {
        var node = MRNGNode.MakeConnection("New Connection", "SSH2", "");
        var parent = SelectedNode is { IsContainer: true } folder ? folder : SelectedNode?.Parent;
        if (parent is not null) parent.AddChild(node);
        else _document.Roots.Add(node);

        var editor = new NodeEditorWindow(node, _document.AllNodes(), _xmlPassword, _document.KdfIterations) { Owner = this };
        if (editor.ShowDialog() == true)
        {
            _isDirty = true;
            RebuildTree(node.Id);
        }
        else
        {
            if (parent is not null) node.RemoveFromParent();
            else _document.Roots.Remove(node);
        }
    }

    private void NewFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = MRNGNode.MakeContainer("New Folder");
        var parent = SelectedNode is { IsContainer: true } target ? target : SelectedNode?.Parent;
        if (parent is not null) parent.AddChild(folder);
        else _document.Roots.Add(folder);

        var editor = new NodeEditorWindow(folder, _document.AllNodes(), _xmlPassword, _document.KdfIterations) { Owner = this };
        if (editor.ShowDialog() == true)
        {
            _isDirty = true;
            RebuildTree(folder.Id);
        }
        else
        {
            if (parent is not null) folder.RemoveFromParent();
            else _document.Roots.Remove(folder);
        }
    }

    private void EditSelected_Click(object sender, RoutedEventArgs e)
    {
        var node = SelectedNode;
        if (node is null)
        {
            DarkDialogWindow.Show(this, L10n.CurrentLanguage == AppLanguage.Polish ? "Ustawienia" : "Settings", L10n.CurrentLanguage == AppLanguage.Polish ? "Najpierw zaznacz folder lub połączenie na liście." : "Select a folder or connection in the sidebar first.");
            return;
        }
        var editor = new NodeEditorWindow(node, _document.AllNodes(), _xmlPassword, _document.KdfIterations) { Owner = this };
        if (editor.ShowDialog() == true)
        {
            _isDirty = true;
            RebuildTree(node.Id);
        }
    }

    private void DuplicateSelected_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNode is null) return;
        var copy = SelectedNode.DeepCopy($"{SelectedNode.Name} (Copy)");
        if (SelectedNode.Parent is not null)
            SelectedNode.Parent.AddChild(copy);
        else
            _document.Roots.Add(copy);

        _isDirty = true;
        RebuildTree(copy.Id);
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        var node = SelectedNode;
        if (node is null) return;
        var list = node.Parent is not null ? node.Parent.Children : _document.Roots;
        int idx = list.IndexOf(node);
        if (idx > 0)
        {
            list.RemoveAt(idx);
            list.Insert(idx - 1, node);
            _isDirty = true;
            RebuildTree(node.Id);
        }
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        var node = SelectedNode;
        if (node is null) return;
        var list = node.Parent is not null ? node.Parent.Children : _document.Roots;
        int idx = list.IndexOf(node);
        if (idx >= 0 && idx < list.Count - 1)
        {
            list.RemoveAt(idx);
            list.Insert(idx + 1, node);
            _isDirty = true;
            RebuildTree(node.Id);
        }
    }

    private void SortTree_Click(object sender, RoutedEventArgs e)
    {
        SortNodesRecursive(_document.Roots);
        _isDirty = true;
        RebuildTree(SelectedNode?.Id);
    }

    private void SortSelectedFolder_Click(object sender, RoutedEventArgs e)
    {
        var target = SelectedNode is { IsContainer: true } f ? f : SelectedNode?.Parent;
        if (target is not null) SortNodesRecursive(target.Children);
        else SortNodesRecursive(_document.Roots);
        _isDirty = true;
        RebuildTree(SelectedNode?.Id);
    }

    private static void SortNodesRecursive(List<MRNGNode> list)
    {
        list.Sort((a, b) =>
        {
            if (a.IsContainer != b.IsContainer)
                return a.IsContainer ? -1 : 1;
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
        foreach (var n in list.Where(x => x.IsContainer))
            SortNodesRecursive(n.Children);
    }

    private void ExpandAll_Click(object sender, RoutedEventArgs e) => RebuildTree(SelectedNode?.Id, forceExpandAll: true);
    private void CollapseAll_Click(object sender, RoutedEventArgs e) => RebuildTree(SelectedNode?.Id, forceExpandAll: false);

    private void SidebarSplitter_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
    {
        _sidebarUserResized = true;
    }

    private void AutoFitSidebarToContent()
    {
        if (_sidebarUserResized || SidebarColumn is null || ConnectionsTree is null) return;
        if (ToggleSidebarMenu is { IsChecked: false }) return;
        if (ActualWidth <= 0) return;

        ConnectionsTree.UpdateLayout();
        double maxItemWidth = 0;

        void MeasureItems(ItemsControl parent, int depth)
        {
            foreach (var obj in parent.Items)
            {
                if (obj is not TreeViewItem tvi) continue;
                if (tvi.Header is FrameworkElement header)
                {
                    header.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                    // 14 px na wcięcie poziomu + 24 px na expander i marginesy
                    double w = header.DesiredSize.Width + (depth * 14.0) + 34.0;
                    if (w > maxItemWidth) maxItemWidth = w;
                }
                if (tvi.IsExpanded)
                    MeasureItems(tvi, depth + 1);
            }
        }

        MeasureItems(ConnectionsTree, 0);
        if (maxItemWidth <= 0) return;

        double maxAutoWidth = ActualWidth * 0.23;
        double targetWidth = Math.Min(maxItemWidth + 16.0, maxAutoWidth);
        SidebarColumn.Width = new GridLength(targetWidth, GridUnitType.Pixel);
        _lastSidebarWidth = SidebarColumn.Width;
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        if (SidebarColumn.ActualWidth > 0 || (SidebarColumn.Width.IsAbsolute && SidebarColumn.Width.Value > 0))
        {
            _lastSidebarWidth = new GridLength(Math.Max(SidebarColumn.ActualWidth, 0), GridUnitType.Pixel);
            SidebarColumn.Width = new GridLength(0);
            ToggleSidebarMenu.IsChecked = false;
        }
        else
        {
            ToggleSidebarMenu.IsChecked = true;
            if (_sidebarUserResized && _lastSidebarWidth.Value > 0)
                SidebarColumn.Width = _lastSidebarWidth;
            else
                AutoFitSidebarToContent();
        }
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNode is null) return;
        var res = DarkDialogWindow.Show(
            this,
            L10n.T("Dialog_DeleteTitle"),
            $"\"{SelectedNode.Name}\"",
            DarkDialogButtons.YesNo);

        if (res != DarkDialogResult.Yes) return;

        if (SelectedNode.Parent is not null)
            SelectedNode.RemoveFromParent();
        else
            _document.Roots.Remove(SelectedNode);

        _isDirty = true;
        RebuildTree();
    }

    private void OpenVault_Click(object sender, RoutedEventArgs e)
    {
        var win = new VaultWindow { Owner = this };
        win.ShowDialog();
    }

    private void OpenBackupsFolder_Click(object sender, RoutedEventArgs e)
    {
        string dir = string.IsNullOrEmpty(_currentFilePath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GhostSocket", "Backups")
            : Path.Combine(Path.GetDirectoryName(_currentFilePath) ?? ".", "Backups");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var ver = GhostSocket.App.Services.GitHubUpdateChecker.GetCurrentVersionString();
        DarkDialogWindow.Show(
            this,
            "O programie GhostSocket",
            $"GhostSocket dla Windows\nWersja: v{ver}\nRepozytorium: https://github.com/aysman/GhostSocket-Windows"
        );
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isDirty) return;
        var res = DarkDialogWindow.Show(
            this,
            L10n.T("Dialog_UnsavedTitle"),
            L10n.T("Dialog_UnsavedBody"),
            DarkDialogButtons.YesNoCancel);

        if (res == DarkDialogResult.Cancel)
            e.Cancel = true;
        else if (res == DarkDialogResult.Yes)
            SaveFile_Click(this, new RoutedEventArgs());
    }

    public async System.Threading.Tasks.Task CheckForAppUpdatesAsync(bool showIfUpToDate)
    {
        var result = await GhostSocket.App.Services.GitHubUpdateChecker.CheckForUpdatesAsync();
        if (result is null)
        {
            if (showIfUpToDate)
                DarkDialogWindow.Show(this, L10n.CurrentLanguage switch { AppLanguage.Polish => "Aktualizacje", AppLanguage.German => "Updates", AppLanguage.French => "Mises à jour", AppLanguage.Spanish => "Actualizaciones", _ => "Updates" }, L10n.CurrentLanguage switch { AppLanguage.Polish => "Nie udało się teraz sprawdzić aktualizacji na GitHubie.", AppLanguage.German => "Auf GitHub konnte derzeit nicht nach Updates gesucht werden.", AppLanguage.French => "Impossible de vérifier les mises à jour sur GitHub pour le moment.", AppLanguage.Spanish => "No se pudieron comprobar actualizaciones en GitHub en este momento.", _ => "Could not check GitHub for updates right now." });
            return;
        }

        if (result.UpdateAvailable)
        {
            string msg = $"A new version of GhostSocket is available!\n\nCurrent: v{result.CurrentVersion}\nLatest:  v{result.LatestVersion}\n\nOpen the download page on GitHub?";
            bool open = false;
            var updateDlg = new Window
            {
                Title = "Update Available",
                Width = 420,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = ThemeBrushes.Rgb(24, 26, 31),
                Foreground = ThemeBrushes.Rgb(226, 232, 240),
                BorderBrush = ThemeBrushes.Rgb(63, 68, 78),
                BorderThickness = new Thickness(1)
            };
            var uStack = new StackPanel { Margin = new Thickness(18) };
            uStack.Children.Add(new TextBlock
            {
                Text = msg,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeBrushes.Rgb(226, 232, 240),
                Margin = new Thickness(0, 0, 0, 16)
            });
            var btnRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
            var noBtn = new Button { Content = "No", Width = 80, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
            var yesBtn = new Button { Content = "Yes", Width = 80, IsDefault = true };
            noBtn.Click += (_, _) => { open = false; updateDlg.Close(); };
            yesBtn.Click += (_, _) => { open = true; updateDlg.Close(); };
            btnRow.Children.Add(noBtn);
            btnRow.Children.Add(yesBtn);
            uStack.Children.Add(btnRow);
            updateDlg.Content = uStack;
            updateDlg.ShowDialog();
            if (open)
                GhostSocket.App.Services.GitHubUpdateChecker.OpenUrl(result.DownloadUrl ?? result.ReleaseUrl);
        }
        else if (showIfUpToDate)
        {
            DarkDialogWindow.Show(this, L10n.CurrentLanguage switch { AppLanguage.Polish => "Wersja aktualna", AppLanguage.German => "Aktuell", AppLanguage.French => "À jour", AppLanguage.Spanish => "Actualizado", _ => "Up to Date" }, L10n.CurrentLanguage switch { AppLanguage.Polish => $"Korzystasz z najnowszej wersji (v{result.CurrentVersion}).", AppLanguage.German => $"Sie verwenden die neueste Version (v{result.CurrentVersion}).", AppLanguage.French => $"Vous utilisez la dernière version (v{result.CurrentVersion}).", AppLanguage.Spanish => $"Estás usando la última versión (v{result.CurrentVersion}).", _ => $"You are running the latest version (v{result.CurrentVersion})." });
        }
    }

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        await CheckForAppUpdatesAsync(showIfUpToDate: true);
    }


    private bool _isMultiExecActive;
    private bool _isBroadcastingInput;
    private readonly Dictionary<TerminalSessionView, Action<string>> _multiExecHandlers = new();
    private MultiExecLayout _multiExecLayout = MultiExecLayout.TwoSideBySide;
    private readonly List<(TabItem Tab, System.Windows.Controls.TabControl Owner, TerminalSessionView View, string Title)> _multiExecBindings = new();

    private void ToggleMultiExec_Click(object sender, RoutedEventArgs e) => OpenMultiExecPicker();
    private void MultiExecConfigure_Click(object sender, RoutedEventArgs e) => OpenMultiExecPicker();
    private void MultiExecExit_Click(object sender, RoutedEventArgs e) { ExitMultiExec(); RefreshPanelTabBar(); }

    private void OpenMultiExecPicker()
    {
        var eligible = new List<MultiExecSessionItem>();
        foreach (var tab in SessionsTabControl.Items.Cast<TabItem>().Concat(SessionsTabControl2.Items.Cast<TabItem>()))
        {
            if (tab.Content is TerminalSessionView tv)
                eligible.Add(new MultiExecSessionItem { Tab = tab, View = tv, Title = GetTabTitle(tab), Host = tab.ToolTip as string ?? "" });
        }
        foreach (var b in _multiExecBindings)
        {
            if (!eligible.Any(x => x.View == b.View))
                eligible.Add(new MultiExecSessionItem { Tab = b.Tab, View = b.View, Title = b.Title, Host = b.Tab.ToolTip as string ?? "" });
        }

        var preselected = _multiExecBindings.Select(x => x.View).ToList();
        var picker = new MultiExecPickerWindow(this, eligible, preselected, _multiExecLayout, _isMultiExecActive);
        bool? ok = picker.ShowDialog();
        if (picker.RequestExit)
        {
            ExitMultiExec(); RefreshPanelTabBar();
            return;
        }
        if (ok == true && picker.ResultSessions.Count >= 2)
        {
            _multiExecLayout = picker.SelectedLayout;
            StartMultiExec(picker.ResultSessions);
        }
    }

    private void StartMultiExec(List<MultiExecSessionItem> selected)
    {
        ExitMultiExec(); RefreshPanelTabBar();
        _isMultiExecActive = true;

        MultiExecGridHost.Children.Clear();
        MultiExecGridHost.RowDefinitions.Clear();
        MultiExecGridHost.ColumnDefinitions.Clear();

        foreach (var item in selected)
        {
            var owner = (ItemsControl.ItemsControlFromItemContainer(item.Tab) as System.Windows.Controls.TabControl) ?? SessionsTabControl;
            owner.Items.Remove(item.Tab);
            item.Tab.Content = null;
            var sourceView = item.View;
            Action<string> handler = text => OnMultiExecBroadcastInput(sourceView, text);
            _multiExecHandlers[sourceView] = handler;
            sourceView.UserInputSent += handler;
            _multiExecBindings.Add((item.Tab, owner, item.View, item.Title));
        }

        MultiExecHeaderTitle.Text = $"MultiExec ({_multiExecBindings.Count})";
        BuildMultiExecGridLayout(_multiExecLayout);

        SessionsSplitGrid.Visibility = Visibility.Collapsed;
        MultiExecHost.Visibility = Visibility.Visible;
    }

    private void ExitMultiExec()
    {
        if (!_isMultiExecActive && _multiExecBindings.Count == 0) return;

        foreach (var b in _multiExecBindings)
        {
            if (_multiExecHandlers.TryGetValue(b.View, out var h))
            {
                b.View.UserInputSent -= h;
                _multiExecHandlers.Remove(b.View);
            }
            if (b.View.Parent is System.Windows.Controls.Panel p) p.Children.Remove(b.View);
            b.Tab.Content = b.View;
            if (!b.Owner.Items.Contains(b.Tab))
                b.Owner.Items.Add(b.Tab);
        }
        var restoredViews = _multiExecBindings.Select(x => x.View).Where(v => v != null).Distinct().ToList();
        _multiExecBindings.Clear();
        MultiExecGridHost.Children.Clear();
        _isMultiExecActive = false;
        foreach (var v in restoredViews) v.ResetAfterMultiExec();
        MultiExecHost.Visibility = Visibility.Collapsed;
        RestoreTerminalsAfterMultiExec(restoredViews);
        SessionsSplitGrid.Visibility = (SessionsTabControl.Items.Count > 0 || SessionsTabControl2.Items.Count > 0)
            ? Visibility.Visible
            : Visibility.Collapsed;

        var activeTab = SessionsTabControl.SelectedItem as TabItem
            ?? (SessionsTabControl.Items.Count > 0 ? SessionsTabControl.Items[0] as TabItem : null);
        if (activeTab is not null)
        {
            SessionsTabControl.SelectedItem = activeTab;
            if (activeTab.Content is TerminalSessionView tv)
                Dispatcher.BeginInvoke(() => tv.FocusTerminal());
        }
    }

    private void OnMultiExecBroadcastInput(TerminalSessionView senderView, string text)
    {
        if (!_isMultiExecActive || MultiExecBroadcastCheck.IsChecked != true || _isBroadcastingInput)
            return;
        _isBroadcastingInput = true;
        try
        {
            foreach (var b in _multiExecBindings)
            {
                if (ReferenceEquals(b.View, senderView))
                    continue;
                b.View.SendRawText(text);
            }
        }
        finally
        {
            _isBroadcastingInput = false;
        }
    }

    private void BuildMultiExecGridLayout(MultiExecLayout layout)
    {
        MultiExecGridHost.Children.Clear();
        MultiExecGridHost.RowDefinitions.Clear();
        MultiExecGridHost.ColumnDefinitions.Clear();

        void AddRows(int n) { for (int i = 0; i < n; i++) MultiExecGridHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); }
        void AddCols(int n) { for (int i = 0; i < n; i++) MultiExecGridHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); }
        void Place(int idx, int r, int c, int rs = 1, int cs = 1)
        {
            if (idx >= _multiExecBindings.Count) return;
            var b = _multiExecBindings[idx];
            var box = new Border
            {
                BorderBrush = ThemeBrushes.Rgb(0x2A, 0x30, 0x3D),
                BorderThickness = new Thickness(1),
                Child = new DockPanel
                {
                    Children =
                    {
                        new TextBlock { Text = b.Title, FontSize = 11, Padding = new Thickness(8, 3, 8, 3), Background = ThemeBrushes.Rgb(0x1E, 0x22, 0x2B), Foreground = System.Windows.Media.Brushes.LightGray }
                    }
                }
            };
            var dock = (DockPanel)box.Child;
            DockPanel.SetDock(dock.Children[0], Dock.Top);
            if (b.View.Parent is System.Windows.Controls.Panel oldP) oldP.Children.Remove(b.View);
            dock.Children.Add(b.View);
            Grid.SetRow(box, r); Grid.SetColumn(box, c);
            Grid.SetRowSpan(box, rs); Grid.SetColumnSpan(box, cs);
            MultiExecGridHost.Children.Add(box);
        }

        switch (layout)
        {
            case MultiExecLayout.TwoSideBySide:
                AddRows(1); AddCols(2); Place(0, 0, 0); Place(1, 0, 1); break;
            case MultiExecLayout.TwoStacked:
                AddRows(2); AddCols(1); Place(0, 0, 0); Place(1, 1, 0); break;
            case MultiExecLayout.ThreeTwoTopOneBottom:
                AddRows(2); AddCols(2); Place(0, 0, 0); Place(1, 0, 1); Place(2, 1, 0, 1, 2); break;
            case MultiExecLayout.ThreeOneTopTwoBottom:
                AddRows(2); AddCols(2); Place(0, 0, 0, 1, 2); Place(1, 1, 0); Place(2, 1, 1); break;
            case MultiExecLayout.ThreeOneLeftTwoRight:
                AddRows(2); AddCols(2); Place(0, 0, 0, 2, 1); Place(1, 0, 1); Place(2, 1, 1); break;
            case MultiExecLayout.ThreeTwoLeftOneRight:
                AddRows(2); AddCols(2); Place(0, 0, 0); Place(1, 1, 0); Place(2, 0, 1, 2, 1); break;
            case MultiExecLayout.FourColumns:
                AddRows(1); AddCols(4); Place(0, 0, 0); Place(1, 0, 1); Place(2, 0, 2); Place(3, 0, 3); break;
            case MultiExecLayout.FourRows:
                AddRows(4); AddCols(1); Place(0, 0, 0); Place(1, 1, 0); Place(2, 2, 0); Place(3, 3, 0); break;
            default:
                AddRows(2); AddCols(2); Place(0, 0, 0); Place(1, 0, 1); Place(2, 1, 0); Place(3, 1, 1); break;
        }
    }

    private static string GetTabTitle(TabItem tab)
    {
        if (tab.Header is StackPanel sp && sp.Children.OfType<TextBlock>().FirstOrDefault() is TextBlock tb)
            return tb.Text;
        return tab.Header?.ToString() ?? "Session";
    }

    private string? _selectedPanel;

    private string GetNormalizedPanel(TabItem tab)
    {
        var p = (tab.Tag as string)?.Trim();
        return string.IsNullOrEmpty(p) ? "Default" : p;
    }

    private void RefreshPanelTabBar()
    {
        var allTabs = SessionsTabControl.Items.Cast<TabItem>()
            .Concat(SessionsTabControl2.Items.Cast<TabItem>())
            .ToList();

        if (allTabs.Count == 0)
        {
            SessionsAreaHost.Visibility = Visibility.Collapsed;
            PanelTabBarBorder.Visibility = Visibility.Collapsed;
            _selectedPanel = null;
            return;
        }

        SessionsAreaHost.Visibility = Visibility.Visible;

        var panels = allTabs
            .Select(GetNormalizedPanel)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (_selectedPanel == null || !panels.Contains(_selectedPanel, StringComparer.OrdinalIgnoreCase))
            _selectedPanel = panels[0];

        // Pokazuj pasek paneli tylko gdy jest > 1 panel (albo zawsze gdy istnieje nazwany panel)
        PanelTabBarBorder.Visibility = (panels.Count > 1 || !string.Equals(panels[0], "Default", StringComparison.OrdinalIgnoreCase))
            ? Visibility.Visible
            : Visibility.Collapsed;

        PanelTabBarHost.Children.Clear();
        foreach (var panel in panels)
        {
            int count = allTabs.Count(t => string.Equals(GetNormalizedPanel(t), panel, StringComparison.OrdinalIgnoreCase));
            bool isSel = string.Equals(panel, _selectedPanel, StringComparison.OrdinalIgnoreCase);

            var sp = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            sp.Children.Add(new TextBlock
            {
                Text = panel,
                FontSize = 12,
                FontWeight = isSel ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isSel ? System.Windows.Media.Brushes.White : ThemeBrushes.Rgb(0x94, 0xA3, 0xB8),
                Margin = new Thickness(0, 0, 6, 0)
            });
            sp.Children.Add(new TextBlock
            {
                Text = count.ToString(),
                FontSize = 10.5,
                Foreground = ThemeBrushes.Rgb(0x94, 0xA3, 0xB8),
                VerticalAlignment = VerticalAlignment.Center
            });

            var btn = new System.Windows.Controls.Button
            {
                Content = sp,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 4, 0),
                BorderThickness = new Thickness(0),
                Background = isSel
                    ? ThemeBrushes.Argb(0x38, 0x3B, 0x82, 0xF6)
                    : System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            var captured = panel;
            btn.Click += (_, _) =>
            {
                _selectedPanel = captured;
                ApplyPanelFilter();
                RefreshPanelTabBar();
            };
            PanelTabBarHost.Children.Add(btn);
        }

        ApplyPanelFilter();
    }

    private void ApplyPanelFilter()
    {
        if (string.IsNullOrEmpty(_selectedPanel)) return;

        foreach (var tc in new[] { SessionsTabControl, SessionsTabControl2 })
        {
            TabItem? firstVisible = null;
            foreach (TabItem tab in tc.Items)
            {
                bool match = string.Equals(GetNormalizedPanel(tab), _selectedPanel, StringComparison.OrdinalIgnoreCase);
                tab.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match && firstVisible == null) firstVisible = tab;
            }
            if (tc.SelectedItem is TabItem sel && sel.Visibility != Visibility.Visible && firstVisible != null)
                tc.SelectedItem = firstVisible;
        }
    }

    private void ConnectionsTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        => RefreshConnectionStatusBar();

    private void RefreshConnectionStatusBar()
    {
        if (ConnectionStatusBarContent is null) return;
        ConnectionStatusBarContent.Children.Clear();

        var node = SelectedNode;
        if (node is null)
        {
            _statusBarPasswordVisible = false;
            _statusBarPasswordNodeId = null;
            ConnectionStatusBarContent.Children.Add(new TextBlock
            {
                Text = L10n.T("StatusBar_NoSelection"),
                Foreground = ThemeBrushes.Rgb(0x94, 0xA3, 0xB8),
                FontSize = 12
            });
            return;
        }

        if (!string.Equals(_statusBarPasswordNodeId, node.Id, StringComparison.OrdinalIgnoreCase))
        {
            _statusBarPasswordVisible = false;
            _statusBarPasswordNodeId = node.Id;
        }

        void AddRow(string label, string value, bool mono = false, string? trailing = null, bool isPassword = false)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var lbl = new TextBlock
            {
                Text = label,
                Width = 72,
                FontSize = 11.5,
                Foreground = ThemeBrushes.Rgb(0x94, 0xA3, 0xB8),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(lbl, Dock.Left);
            row.Children.Add(lbl);

            var copyBtn = new System.Windows.Controls.Button
            {
                Content = new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.Copy24, FontSize = 14 },
                Padding = new Thickness(4, 2, 4, 2),
                Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = ThemeBrushes.Rgb(0x94, 0xA3, 0xB8),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"{L10n.T("StatusBar_Copy")}: {label}",
                IsEnabled = !string.IsNullOrEmpty(value)
            };
            var captured = value;
            copyBtn.Click += (_, _) =>
            {
                if (!string.IsNullOrEmpty(captured))
                    System.Windows.Clipboard.SetText(captured);
            };
            DockPanel.SetDock(copyBtn, Dock.Right);
            row.Children.Add(copyBtn);

            if (isPassword)
            {
                var eyeBtn = new System.Windows.Controls.Button
                {
                    Content = new Wpf.Ui.Controls.SymbolIcon
                    {
                        Symbol = _statusBarPasswordVisible ? Wpf.Ui.Controls.SymbolRegular.EyeOff24 : Wpf.Ui.Controls.SymbolRegular.Eye24,
                        FontSize = 14
                    },
                    Padding = new Thickness(4, 2, 4, 2),
                    Background = System.Windows.Media.Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = ThemeBrushes.Rgb(0x94, 0xA3, 0xB8),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = L10n.CurrentLanguage switch
                    {
                        AppLanguage.Polish => _statusBarPasswordVisible ? "Ukryj hasło" : "Pokaż hasło",
                        AppLanguage.German => _statusBarPasswordVisible ? "Passwort verbergen" : "Passwort anzeigen",
                        AppLanguage.French => _statusBarPasswordVisible ? "Masquer le mot de passe" : "Afficher le mot de passe",
                        AppLanguage.Spanish => _statusBarPasswordVisible ? "Ocultar contraseña" : "Mostrar contraseña",
                        _ => _statusBarPasswordVisible ? "Hide password" : "Show password"
                    },
                    IsEnabled = !string.IsNullOrEmpty(value)
                };
                eyeBtn.Click += (_, _) =>
                {
                    _statusBarPasswordVisible = !_statusBarPasswordVisible;
                    RefreshConnectionStatusBar();
                };
                DockPanel.SetDock(eyeBtn, Dock.Right);
                row.Children.Add(eyeBtn);
            }

            if (!string.IsNullOrEmpty(trailing))
            {
                var tr = new TextBlock
                {
                    Text = trailing,
                    FontSize = 11,
                    Foreground = ThemeBrushes.Rgb(0x94, 0xA3, 0xB8),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 4, 0)
                };
                DockPanel.SetDock(tr, Dock.Right);
                row.Children.Add(tr);
            }

            string displayValue = string.IsNullOrEmpty(value)
                ? "—"
                : (isPassword && !_statusBarPasswordVisible ? "••••••••" : value);

            row.Children.Add(new TextBlock
            {
                Text = displayValue,
                FontSize = 12,
                FontFamily = mono ? new System.Windows.Media.FontFamily("Consolas") : System.Windows.SystemFonts.MessageFontFamily,
                Foreground = string.IsNullOrEmpty(value)
                    ? ThemeBrushes.Rgb(0x64, 0x74, 0x8B)
                    : ThemeBrushes.Rgb(0xE2, 0xE8, 0xF0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            ConnectionStatusBarContent.Children.Add(row);
        }

        if (node.IsContainer)
        {
            AddRow(L10n.T("StatusBar_Name"), node.Name, mono: false, trailing: $"{node.Children.Count} {L10n.T("StatusBar_Elements")}");
        }
        else
        {
            string pwdLabel = L10n.CurrentLanguage switch
            {
                AppLanguage.Polish => "Hasło",
                AppLanguage.German => "Passwort",
                AppLanguage.French => "Mot de passe",
                AppLanguage.Spanish => "Contraseña",
                _ => "Password"
            };
            AddRow(L10n.T("StatusBar_Name"), node.Name);
            AddRow(L10n.T("StatusBar_Host"), node.Hostname, mono: true);
            AddRow(L10n.T("StatusBar_User"), node.Username, mono: true);
            AddRow(pwdLabel, DecryptNodePassword(node), mono: true, isPassword: true);
            if (!string.IsNullOrEmpty(node.Domain))
                AddRow(L10n.T("StatusBar_Domain"), node.Domain, mono: true);
        }
    }

    private readonly HashSet<string> _activeNodeIds = new(StringComparer.OrdinalIgnoreCase);

    private static FrameworkElement CreateConnectedBadge()
    {
        var g = new Grid
        {
            Width = 8,
            Height = 8,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -2, -1)
        };
        g.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = ThemeBrushes.Rgb(0x22, 0xC5, 0x5E),
            Stroke = ThemeBrushes.Argb(0x66, 0x00, 0x00, 0x00),
            StrokeThickness = 0.5
        });
        g.Children.Add(new System.Windows.Shapes.Polygon
        {
            Points = new PointCollection(new[] { new System.Windows.Point(2.8, 2.0), new System.Windows.Point(2.8, 6.0), new System.Windows.Point(6.2, 4.0) }),
            Fill = System.Windows.Media.Brushes.White
        });
        return g;
    }

    private void UpdateTreeConnectedBadges()
    {
        void Walk(ItemsControl ic)
        {
            foreach (var obj in ic.Items)
            {
                if (obj is not TreeViewItem tvi) continue;
                if (tvi.Tag is MRNGNode n && !n.IsContainer && tvi.Header is StackPanel sp && sp.Children.Count > 0 && sp.Children[0] is Grid iconGrid)
                {
                    if (iconGrid.Children.Count > 1)
                        iconGrid.Children[1].Visibility = _activeNodeIds.Contains(n.Id) ? Visibility.Visible : Visibility.Collapsed;
                }
                Walk(tvi);
            }
        }
        Walk(ConnectionsTree);
    }

    private bool _sessionLogActive;
    private string? _sessionLogActivePath;

    private void NewConnectionMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.ContextMenu is not null)
        {
            fe.ContextMenu.PlacementTarget = fe;
            fe.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            fe.ContextMenu.IsOpen = true;
        }
    }

    private void NewConnectionProtocol_Click(object sender, RoutedEventArgs e)
    {
        NewConnection_Click(sender, e);
    }

    private void SessionLogMenu_Click(object sender, RoutedEventArgs e)
    {
        if (SessionLogToggleMenuItem is not null)
            SessionLogToggleMenuItem.Header = _sessionLogActive ? L10n.T("SessionLog_Stop") : L10n.T("SessionLog_Start");
        if (SessionLogRevealMenuItem is not null)
            SessionLogRevealMenuItem.IsEnabled = !string.IsNullOrEmpty(_sessionLogActivePath) && System.IO.File.Exists(_sessionLogActivePath);

        if (sender is FrameworkElement fe && fe.ContextMenu is not null)
        {
            fe.ContextMenu.PlacementTarget = fe;
            fe.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            fe.ContextMenu.IsOpen = true;
        }
    }

    private void SessionLogToggle_Click(object sender, RoutedEventArgs e)
    {
        _sessionLogActive = !_sessionLogActive;
        if (_sessionLogActive)
        {
            var logsDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GhostSocket",
                "Logs");
            System.IO.Directory.CreateDirectory(logsDir);
            _sessionLogActivePath = System.IO.Path.Combine(logsDir, $"session_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            StatusText.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => $"Log sesji: nagrywanie do {System.IO.Path.GetFileName(_sessionLogActivePath)}", AppLanguage.German => $"Sitzungsprotokoll: Aufnahme in {System.IO.Path.GetFileName(_sessionLogActivePath)}", AppLanguage.French => $"Journal de session : enregistrement dans {System.IO.Path.GetFileName(_sessionLogActivePath)}", AppLanguage.Spanish => $"Registro de sesión: grabando en {System.IO.Path.GetFileName(_sessionLogActivePath)}", _ => $"Session Log: recording to {System.IO.Path.GetFileName(_sessionLogActivePath)}" };
        }
        else
        {
            StatusText.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => "Log sesji: zatrzymany", AppLanguage.German => "Sitzungsprotokoll: gestoppt", AppLanguage.French => "Journal de session : arrêté", AppLanguage.Spanish => "Registro de sesión: detenido", _ => "Session Log: stopped" };
        }
    }

    private void SessionLogOption_Click(object sender, RoutedEventArgs e) { }

    private void SessionLogReveal_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_sessionLogActivePath) && System.IO.File.Exists(_sessionLogActivePath))
            {
            var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            psi.ArgumentList.Add($"/select,{_sessionLogActivePath}");
            System.Diagnostics.Process.Start(psi);
        }
    }

    private void RestoreTerminalsAfterMultiExec(IEnumerable<TerminalSessionView>? sessions = null)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
        {
            if (sessions != null)
            {
                foreach (var view in sessions)
                {
                    if (view == null) continue;
                    view.IsEnabled = true;
                    view.Visibility = Visibility.Visible;
                    view.Focusable = true;
                    view.InvalidateMeasure();
                    view.InvalidateArrange();
                }
            }

            if (Content is FrameworkElement root)
            {
                root.InvalidateMeasure();
                root.InvalidateArrange();
            }
        }));
    }

    private void ToolbarFind_Click(object sender, RoutedEventArgs e)
    {
        var activeTabControl = (_splitMode != SplitOrientationMode.None && _activePaneIndex == 2)
            ? SessionsTabControl2
            : SessionsTabControl;

        if (activeTabControl.SelectedItem is TabItem { Content: TerminalSessionView tv })
            tv.ToggleSearchBar();
        else if (SessionsTabControl.SelectedItem is TabItem { Content: TerminalSessionView tv1 })
            tv1.ToggleSearchBar();
        else if (SessionsTabControl2.SelectedItem is TabItem { Content: TerminalSessionView tv2 })
            tv2.ToggleSearchBar();
    }
}