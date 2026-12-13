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
    private GridLength _lastSidebarWidth = new(0.23, GridUnitType.Star);

    public MainWindow()
    {
        var savedLang = AppSettingsWindow.ResolveLanguageFromTag(GhostSocket.App.Services.AppSettingsStore.Current.InterfaceLanguage);
        var setLangInit = typeof(L10n).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .FirstOrDefault(m => m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(AppLanguage));
        setLangInit?.Invoke(null, new object[] { savedLang });
        InitializeComponent();
        Width = Math.Clamp(SystemParameters.WorkArea.Width * 0.68, 960, 1220);
        Height = Math.Clamp(SystemParameters.WorkArea.Height * 0.72, 600, 760);

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Open, (_, _) => OpenFile_Click(this, new RoutedEventArgs())));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => SaveFile_Click(this, new RoutedEventArgs())));

        L10n.LanguageChanged += ApplyLocalization;
        ApplyLocalization();
        if (IsLoaded) EnforceToolbarMinimumWidth();
        LoadDefaultOrSampleTree();
        Closing += OnMainWindowClosing;
        Loaded += (_, _) => EnforceToolbarMinimumWidth();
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
        ToolbarSaveBtn.Content = L10n.T("File_Save");
        ToolbarNewConnBtn.Content = "+ " + L10n.T("Edit_NewConn");
        ToolbarNewFolderBtn.Content = "+ " + L10n.T("Edit_NewFolder");
        ToolbarSettingsBtn.Content = "⚙ " + L10n.T("Edit_Settings").TrimEnd('.');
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
        string user = GetNodeUsername(node);
        string domain = node.Resolved("Domain", "InheritDomain") ?? "";
        string pwd = node.ResolvedVaultCredential?.Password ?? "";
        int port = GetNodePort(node);

        string expanded = commandTemplate
            .Replace("%Host%", node.Hostname ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("%Username%", user, StringComparison.OrdinalIgnoreCase)
            .Replace("%Port%", port.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("%Password%", pwd, StringComparison.OrdinalIgnoreCase)
            .Replace("%Domain%", domain, StringComparison.OrdinalIgnoreCase)
            .Replace("%Name%", node.Name ?? "", StringComparison.OrdinalIgnoreCase);

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c start \"\" cmd /k {expanded}",
            UseShellExecute = true
        });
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

        string? winScp = winScpCandidates.FirstOrDefault(System.IO.File.Exists);
        if (winScp is not null)
        {
            string url = $"sftp://{userPrefix}{node.Hostname}:{port}/";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = winScp,
                Arguments = $"\"{url}\"",
                UseShellExecute = true
            });
            return;
        }

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/k sftp -P {port} {userPrefix}{node.Hostname}",
            UseShellExecute = true
        });
    }

    private void LaunchExternalCli(MRNGNode node, string tool)
    {
        if (string.IsNullOrWhiteSpace(node.Hostname)) return;
        string user = GetNodeUsername(node);
        string userPrefix = string.IsNullOrWhiteSpace(user) ? "" : $"{user}@";
        int port = GetNodePort(node);

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/k {tool} -p {port} {userPrefix}{node.Hostname}",
            UseShellExecute = true
        });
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
        RebuildTree();
    }

    private void UpdateActiveFileLabels()
    {
        if (string.IsNullOrEmpty(_currentFilePath))
        {
            ActiveFileTitle.Text = "untitled.xml";
            ActiveFilePathSub.Text = "Unsaved";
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
                DarkDialogWindow.Show(this, "Open Error", $"Failed to open file:\n{ex.Message}");
                return;
            }
        }
    }

    private void RebuildTree(string? selectNodeId = null, bool? forceExpandAll = null)
    {
        string filter = SearchBox.Text.Trim();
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
        headerPanel.Children.Add(new System.Windows.Controls.Image { Source = NodeIconCatalog.ResolveImage(node), Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        headerPanel.Children.Add(new TextBlock
        {
            Text = node.Name,
            Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
            FontWeight = node.IsContainer ? FontWeights.SemiBold : FontWeights.Normal
        });

        if (!node.IsContainer && !string.IsNullOrEmpty(node.Hostname))
        {
            headerPanel.Children.Add(new TextBlock
            {
                Text = $"  ({node.Hostname})",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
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
        if (string.IsNullOrWhiteSpace(node.Hostname))
        {
            DarkDialogWindow.Show(this, "Missing Hostname", $"Connection \"{node.Name}\" does not have a hostname configured.");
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
                var rdpHost = new EmbeddedRdpHost(node, spec);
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

                var sshClient = new SshSessionClient(node.Hostname, node.Port, node.Username, password, hops);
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
                DarkDialogWindow.Show(this, "Unsupported Protocol", $"Protocol {node.ProtocolType} is not supported in embedded tabs yet.");
                return;
            }
        }

        var tabItem = new TabItem();
        var headerStack = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 3, 4, 3) };
        headerStack.Children.Add(new TextBlock
        {
            Text = $"{node.Name} ({node.ProtocolType})",
            Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        });

        var closeBtn = new Button
        {
            Content = "✕",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Padding = new Thickness(6, 2, 6, 2),
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        closeBtn.Click += (_, _) =>
        {
            cleanupAction?.Invoke();
            SessionsTabControl.Items.Remove(tabItem);
            if (SessionsTabControl.Items.Count == 0)
            {
                SessionsTabControl.Visibility = Visibility.Collapsed;
                EmptyStatePanel.Visibility = Visibility.Visible;
            }
        };
        headerStack.Children.Add(closeBtn);

        tabItem.Header = headerStack;
        tabItem.Content = sessionContent;

        EmptyStatePanel.Visibility = Visibility.Collapsed;
        SessionsTabControl.Visibility = Visibility.Visible;
        SessionsTabControl.Items.Add(tabItem);
        SessionsTabControl.SelectedItem = tabItem;

        if (sessionContent is TerminalSessionView tv)
            Dispatcher.BeginInvoke(() => tv.FocusTerminal());

        StatusText.Text = $"Opened session: {node.Name} ({node.Hostname})";
    }

    private void SessionsTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SessionsTabControl.SelectedItem is TabItem { Content: TerminalSessionView tv })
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
            DarkDialogWindow.Show(this, "Merge Error", $"XML merge failed:\n{ex.Message}");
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
        BackupManager.CreateRollingBackup(_currentFilePath);

        if (string.IsNullOrEmpty(_document.Protected))
            _document.Protected = MRNGCrypto.MakeProtected(_xmlPassword, _document.KdfIterations) ?? "";

        string? xml = ConfConsSerializer.Serialize(_document, _xmlPassword);
        if (xml is null)
        {
            DarkDialogWindow.Show(this, "Save Error", "Failed to serialize XML document.");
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
        StatusText.Text = "Updated XML encryption password (save the file to persist changes).";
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
            StatusText.Text = $"Imported {res.Connections} connections from Royal TS ({res.DocumentName})";
        }
        catch (Exception ex)
        {
            DarkDialogWindow.Show(this, "Import Error", $"Royal TS import failed:\n{ex.Message}");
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
            DarkDialogWindow.Show(this, "Settings", "Select a folder or connection in the sidebar first.");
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

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        if (SidebarColumn.Width.Value > 0)
        {
            _lastSidebarWidth = SidebarColumn.Width;
            SidebarColumn.Width = new GridLength(0);
            ToggleSidebarMenu.IsChecked = false;
        }
        else
        {
            SidebarColumn.Width = _lastSidebarWidth.Value > 0 ? _lastSidebarWidth : new GridLength(0.23, GridUnitType.Star);
            ToggleSidebarMenu.IsChecked = true;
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
        DarkDialogWindow.Show(
            this,
            "About GhostSocket",
            "GhostSocket for Windows (.NET 9)\nCompatible with mRemoteNG XML (AES-256-GCM) and macOS Credential Vault.");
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
}













