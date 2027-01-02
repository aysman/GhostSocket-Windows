using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GhostSocket.App.Services;
using GhostSocket.Core;
using Wpf.Ui.Controls;
using ComboBox = System.Windows.Controls.ComboBox;

namespace GhostSocket.App;

public partial class NodeEditorWindow : FluentWindow
{
    private readonly MRNGNode _node;
    private readonly string _xmlPassword;
    private readonly int _kdfIterations;
    private readonly List<MRNGNode> _allNodes;

    private enum CredSourceKind { None, Custom, VaultEntry, CreateInVault }

    private sealed record CredSourceChoice(CredSourceKind Kind, Guid? VaultId, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record JumpChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    public NodeEditorWindow(MRNGNode node, IEnumerable<MRNGNode> allNodes, string xmlPassword, int kdfIterations)
    {
        InitializeComponent();
        ApplyNodeEditorExtraLocalization();
        _node = node;
        _xmlPassword = xmlPassword;
        _kdfIterations = kdfIterations;
        _allNodes = allNodes.ToList();

        Loaded += (_, _) => ApplyCompactProportionalSize();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
                e.Handled = true;
            }
        };

        ApplyEditorLocalization();

        HeaderIcon.Source = NodeIconCatalog.ResolveImage(node);
        if (InheritIconCheck is not null)
        {
            bool nodeHasParent = node.Parent is not null;
            InheritIconCheck.Visibility = nodeHasParent ? Visibility.Visible : Visibility.Collapsed;
            bool iconIsInherited = string.Equals(node.Attributes.GetValueOrDefault("InheritIcon"), "true", StringComparison.OrdinalIgnoreCase);
            InheritIconCheck.IsChecked = iconIsInherited;
            IconCombo.IsEnabled = !iconIsInherited;
        }
        if (SharedFolderBox is not null)
        {
            string existingFolder = node.Attributes.GetValueOrDefault("RedirectDiskDrivesCustom")
                ?? node.Attributes.GetValueOrDefault("SharedFolder")
                ?? "";
            SharedFolderBox.Text = (node.Parent is not null && (string.Equals(node.Attributes.GetValueOrDefault("InheritRedirectDiskDrivesCustom"), "true", StringComparison.OrdinalIgnoreCase) || string.Equals(node.Attributes.GetValueOrDefault("InheritSharedFolder"), "true", StringComparison.OrdinalIgnoreCase))) ? node.Parent.RedirectDiskDrivesCustom : existingFolder;
            bool hasParentForShare = node.Parent is not null;
            InheritSharedFolderCheck.Visibility = hasParentForShare ? Visibility.Visible : Visibility.Collapsed;
            bool inheritShare = hasParentForShare &&
                (string.Equals(node.Attributes.GetValueOrDefault("InheritRedirectDiskDrivesCustom"), "true", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(node.Attributes.GetValueOrDefault("InheritSharedFolder"), "true", StringComparison.OrdinalIgnoreCase));
            InheritSharedFolderCheck.IsChecked = inheritShare;
            SharedFolderBox.IsEnabled = !inheritShare;
            BrowseNodeSharedFolderBtn.IsEnabled = !inheritShare;
            ClearNodeSharedFolderBtn.IsEnabled = !inheritShare;
        }
        if (false) {
        }
        HeaderTitle.Text = node.IsContainer ? L10n.T("Ed_FolderTitle") : L10n.T("Ed_HostTitle");
        HeaderSubtitle.Text = node.Name;
        WindowTitleBar.Title = $"{HeaderTitle.Text} — {node.Name}";

        NameBox.Text = node.Name;
        bool hasParentForPanel = node.Parent is not null;
        bool inheritPanel = hasParentForPanel && string.Equals(node.Attributes.GetValueOrDefault("InheritPanel"), "true", StringComparison.OrdinalIgnoreCase);
        InheritPanelCheck.IsEnabled = hasParentForPanel;
        InheritPanelCheck.IsChecked = inheritPanel;
        PanelBox.Text = inheritPanel ? (node.Parent!.Panel ?? "General") : (node.Attributes.GetValueOrDefault("Panel") ?? "General");
        PanelBox.IsEnabled = !inheritPanel;
        DescrBox.Text = node.Attributes.GetValueOrDefault("Descr") ?? "";
        ExtAppBox.Text = node.Attributes.GetValueOrDefault("ExtApp") ?? "";

        // Icons catalog
        foreach (var iconOpt in NodeIconCatalog.All)
            IconCombo.Items.Add(iconOpt);

        string savedIcon = node.Attributes.GetValueOrDefault("Icon") ?? "";
        int iconIdx = 0;
        for (int i = 0; i < IconCombo.Items.Count; i++)
        {
            if (IconCombo.Items[i] is NodeIconOption opt && opt.Key.Equals(savedIcon, StringComparison.OrdinalIgnoreCase))
            {
                iconIdx = i;
                break;
            }
        }
        IconCombo.SelectedIndex = iconIdx;

        // Connection & Inheritance
        bool hasParent = node.Parent is not null;
        InheritProtocolCheck.IsEnabled = hasParent;
        InheritPortCheck.IsEnabled = hasParent;
        InheritProtocolCheck.IsChecked = hasParent && node.Attributes.GetValueOrDefault("InheritProtocol") == "true";
        InheritPortCheck.IsChecked = hasParent && node.Attributes.GetValueOrDefault("InheritPort") == "true";

        string proto = node.Attributes.GetValueOrDefault("Protocol") ?? "RDP";
        SelectComboByPrefix(ProtocolBox, proto);
        HostBox.Text = node.Hostname;
        PortBox.Text = node.Attributes.GetValueOrDefault("Port") ?? (MRNGNode.DefaultPort(proto)?.ToString() ?? "3389");
        OpeningCmdBox.Text = node.Attributes.GetValueOrDefault("OpeningCommand") ?? "";

        // Jump Hosts
        JumpHostCombo.Items.Add(new JumpChoice("", "— None —"));
        foreach (var candidate in _allNodes.Where(n => !n.IsContainer && n.Id != node.Id && n.ProtocolType is "SSH1" or "SSH2"))
        {
            JumpHostCombo.Items.Add(new JumpChoice(candidate.Id, $"{candidate.Name} ({candidate.Hostname})"));
        }
        string currentJump = node.JumpConnectionId;
        JumpHostCombo.SelectedIndex = 0;
        for (int i = 1; i < JumpHostCombo.Items.Count; i++)
        {
            if (JumpHostCombo.Items[i] is JumpChoice jc && jc.Id == currentJump)
            {
                JumpHostCombo.SelectedIndex = i;
                break;
            }
        }
        EnableJumpHostCheck.IsChecked = !string.IsNullOrEmpty(currentJump) && JumpHostCombo.SelectedIndex > 0;
        JumpHostPickerRow.Visibility = EnableJumpHostCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        // Credentials
        CredSourceCombo.Items.Add(new CredSourceChoice(CredSourceKind.None, null, L10n.T("Ed_CredNone")));
        CredSourceCombo.Items.Add(new CredSourceChoice(CredSourceKind.Custom, null, L10n.T("Ed_CredCustom")));
        OobVaultCombo.Items.Add(new CredSourceChoice(CredSourceKind.Custom, null, L10n.T("Ed_CredCustom")));
        foreach (var cred in VaultStore.Shared.Credentials)
        {
            CredSourceCombo.Items.Add(new CredSourceChoice(CredSourceKind.VaultEntry, cred.Id, $"🔑 {cred.Name} ({cred.Username})"));
            OobVaultCombo.Items.Add(new CredSourceChoice(CredSourceKind.VaultEntry, cred.Id, $"🔑 {cred.Name} ({cred.Username})"));
        }
        CredSourceCombo.Items.Add(new CredSourceChoice(CredSourceKind.CreateInVault, null, L10n.CurrentLanguage switch { AppLanguage.Polish => "➕ Nowe poświadczenie w magazynie...", AppLanguage.German => "➕ Neue Zugangsdaten im Tresor...", AppLanguage.French => "➕ Nouvel identifiant dans le coffre...", AppLanguage.Spanish => "➕ Nueva credencial en la bóveda...", _ => "➕ New credential in Vault..." }));

        string rawUser = node.Attributes.GetValueOrDefault("Username") ?? "";
        string rawDomain = node.Attributes.GetValueOrDefault("Domain") ?? "";
        string encPass = node.Attributes.GetValueOrDefault("Password") ?? "";
        string rawPass = !string.IsNullOrEmpty(encPass) ? (MRNGCrypto.Decrypt(encPass, _xmlPassword, _kdfIterations) ?? "") : "";

        UserBox.Text = rawUser;
        DomainBox.Text = rawDomain;
        PassBox.Password = rawPass;

        bool isInherited = hasParent &&
                           (node.Attributes.GetValueOrDefault(MRNGNode.InheritCredentialIdAttribute) == "true" ||
                            node.Attributes.GetValueOrDefault("InheritUsername") == "true" ||
                            node.Attributes.GetValueOrDefault("InheritPassword") == "true");
        InheritCredCheck.IsEnabled = hasParent;
        InheritCredCheck.IsChecked = isInherited;

        if (Guid.TryParse(node.CredentialId, out var parsedVaultGuid))
        {
            int idx = 0;
            for (int i = 0; i < CredSourceCombo.Items.Count; i++)
            {
                if (CredSourceCombo.Items[i] is CredSourceChoice c && c.VaultId == parsedVaultGuid)
                {
                    idx = i;
                    break;
                }
            }
            CredSourceCombo.SelectedIndex = idx;
        }
        else if (!string.IsNullOrEmpty(rawUser) || !string.IsNullOrEmpty(rawDomain) || !string.IsNullOrEmpty(rawPass))
        {
            CredSourceCombo.SelectedIndex = 1;
        }
        else
        {
            CredSourceCombo.SelectedIndex = 0;
        }

        // OOB Console
        InheritOobCheck.IsEnabled = hasParent;
        InheritOobCheck.IsChecked = hasParent && node.Attributes.GetValueOrDefault("InheritOOBConsoleMode") == "true";
        OobConsoleCheck.IsChecked = node.Attributes.GetValueOrDefault("OOBConsoleMode") == "true";

        OobVaultCombo.SelectedIndex = 0;
        if (Guid.TryParse(node.Attributes.GetValueOrDefault("OOBCredentialId"), out var oobGuid))
        {
            for (int i = 1; i < OobVaultCombo.Items.Count; i++)
            {
                if (OobVaultCombo.Items[i] is CredSourceChoice vc && vc.VaultId == oobGuid)
                {
                    OobVaultCombo.SelectedIndex = i;
                    break;
                }
            }
        }
        OobUserBox.Text = node.Attributes.GetValueOrDefault("OOBUsername") ?? "";
        string encOobPass = node.Attributes.GetValueOrDefault("OOBPassword") ?? "";
        if (!string.IsNullOrEmpty(encOobPass))
            OobPassBox.Password = MRNGCrypto.Decrypt(encOobPass, _xmlPassword, _kdfIterations) ?? "";
        string encOobEnable = node.Attributes.GetValueOrDefault("OOBEnablePassword") ?? "";
        if (!string.IsNullOrEmpty(encOobEnable))
            OobEnableBox.Password = MRNGCrypto.Decrypt(encOobEnable, _xmlPassword, _kdfIterations) ?? "";

        // Advanced / RDP
        InheritGatewayCheck.IsEnabled = hasParent;
        InheritGatewayCheck.IsChecked = hasParent && node.Attributes.GetValueOrDefault("InheritRDGatewayUsageMethod") == "true";
        string gwUsage = node.Attributes.GetValueOrDefault("RDGatewayUsageMethod") ?? "Never";
        SelectComboByPrefix(GatewayUsageCombo, gwUsage);
        GatewayHostBox.Text = node.Attributes.GetValueOrDefault("RDGatewayHostname") ?? "";

        string authLvl = node.Attributes.GetValueOrDefault("AuthenticationLevel") ?? "WarnOnFailedAuth";
        SelectComboByPrefix(AuthLevelCombo, authLvl);

        AutoResizeCheck.IsChecked = node.AutomaticResize;
        RedirectDrivesCheck.IsChecked = node.RedirectDiskDrives;
        RedirectPrintersCheck.IsChecked = node.Resolved("RedirectPrinters", "InheritRedirectPrinters") == "true";
        ConsoleSessionCheck.IsChecked = node.Resolved("ConnectToConsole", "InheritUseConsoleSession") == "true";

        ApplyInheritanceStates();
        UpdateProtocolContextVisibility();
        UpdateCredentialSourceState();
        UpdateOobPanelState();
    }

    private void ApplyInheritanceStates()
    {
        if (ProtocolBox is null || PortBox is null) return;

        // 1. Protocol inheritance lock + read-only preview
        bool inheritProto = InheritProtocolCheck.IsChecked == true && _node.Parent is not null;
        ProtocolBox.IsEnabled = !inheritProto;
        if (inheritProto)
        {
            string parentProto = _node.Parent!.ProtocolType;
            SelectComboByPrefix(ProtocolBox, parentProto);
        }

        // 2. Port inheritance lock + read-only preview
        bool inheritPort = InheritPortCheck.IsChecked == true && _node.Parent is not null;
        PortBox.IsEnabled = !inheritPort;
        if (inheritPort)
        {
            string effectiveProto = (ProtocolBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? _node.Parent!.ProtocolType;
            int parentPort = _node.Parent!.Attributes.TryGetValue("Port", out var pStr) && int.TryParse(pStr, out var pNum)
                ? pNum
                : (MRNGNode.DefaultPort(effectiveProto) ?? 22);
            PortBox.Text = parentPort.ToString();
        }

        // 3. Gateway inheritance lock + read-only preview
        bool inheritGw = InheritGatewayCheck.IsChecked == true && _node.Parent is not null;
        GatewayUsageCombo.IsEnabled = !inheritGw;
        GatewayHostBox.IsEnabled = !inheritGw;
        if (inheritGw)
        {
            string parentGwUsage = _node.Parent!.Resolved("RDGatewayUsageMethod", "InheritRDGatewayUsageMethod") ?? "Never";
            SelectComboByPrefix(GatewayUsageCombo, parentGwUsage);
            GatewayHostBox.Text = _node.Parent!.Resolved("RDGatewayHostname", "InheritRDGatewayHostname") ?? "";
        }

        // 4. OOB inheritance lock + read-only preview
        bool inheritOob = InheritOobCheck.IsChecked == true && _node.Parent is not null;
        OobConsoleCheck.IsEnabled = !inheritOob;
        OobFieldsPanel.IsEnabled = !inheritOob;
        if (inheritOob)
        {
            OobConsoleCheck.IsChecked = _node.Parent!.Resolved("OOBConsoleMode", "InheritOOBConsoleMode") == "true";
        }
    }

    private void InheritProtocolCheck_Changed(object sender, RoutedEventArgs e)
    {
        ApplyInheritanceStates();
        UpdateProtocolContextVisibility();
    }

    private void InheritPortCheck_Changed(object sender, RoutedEventArgs e) => ApplyInheritanceStates();
    private void InheritGatewayCheck_Changed(object sender, RoutedEventArgs e) => ApplyInheritanceStates();
    private void InheritOobCheck_Changed(object sender, RoutedEventArgs e)
    {
        ApplyInheritanceStates();
        UpdateOobPanelState();
    }

    private void GatewayUsageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GatewayHostRow is null) return;
        string usage = (GatewayUsageCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Never";
        GatewayHostRow.Visibility = usage.Equals("Never", StringComparison.OrdinalIgnoreCase) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void EnableJumpHostCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (JumpHostPickerRow is null) return;
        JumpHostPickerRow.Visibility = EnableJumpHostCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void IconCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IconCombo.SelectedItem is NodeIconOption opt)
            HeaderIcon.Source = opt.Icon;
    }

    private void ApplyEditorLocalization()
    {
        NavGeneralLabel.Text = L10n.T("Ed_TabGeneral");
        NavConnectionLabel.Text = L10n.T("Ed_TabConnection");
        NavCredentialsLabel.Text = L10n.T("Ed_TabCredentials");
        NavAppearanceLabel.Text = L10n.T("Ed_TabAppearance");
        NavAdvancedLabel.Text = L10n.T("Ed_TabRdp");

        SecGeneralTitle.Text = L10n.T("Ed_TabGeneral");
        SecConnectionTitle.Text = L10n.T("Ed_TabConnection");
        SecCredentialsTitle.Text = L10n.T("Ed_TabCredentials");
        SecAppearanceTitle.Text = L10n.T("Ed_TabAppearance");
        SecRdpTitle.Text = L10n.T("Ed_TabRdp");

        LblDisplayName.Text = L10n.T("Ed_DisplayName");
        LblPanel.Text = L10n.T("Ed_Panel");
        LblDescription.Text = L10n.T("Ed_Description");
        LblExtApp.Text = L10n.T("Ed_ExtApp");

        LblProtocol.Text = _node.IsContainer ? L10n.T("Ed_DefaultProtocol") : L10n.T("Ed_Protocol");
        LblHost.Text = L10n.T("Ed_Host");
        LblPort.Text = L10n.T("Ed_Port");
        LblJumpHostToggle.Text = L10n.T("Ed_JumpHost");
        LblOpeningCmd.Text = L10n.T("Ed_OpeningCmd");

        LblCredSource.Text = L10n.T("Ed_CredSource");
        LblUsername.Text = L10n.T("Ed_Username");
        LblDomain.Text = L10n.T("Ed_Domain");
        LblPassword.Text = L10n.T("Ed_Password");

        InheritPanelCheck.Content = L10n.T("Ed_Inherit");
        InheritProtocolCheck.Content = L10n.T("Ed_Inherit");
        InheritPortCheck.Content = L10n.T("Ed_Inherit");
        InheritSharedFolderCheck.Content = L10n.T("Ed_Inherit");
        InheritCredCheck.Content = L10n.T("Ed_Inherit");
        InheritOobCheck.Content = L10n.T("Ed_Inherit");
        InheritGatewayCheck.Content = L10n.T("Ed_Inherit");

        ResetSizeBtn.Content = "↺ " + L10n.T("Ed_ResetSize");
        DiscardBtn.Content = L10n.T("Ed_Discard");
        ApplyCloseBtn.Content = L10n.T("Ed_ApplyClose");
    }

    private void ApplyCompactProportionalSize()
    {
        double refW = Owner?.ActualWidth > 0 ? Owner.ActualWidth : SystemParameters.WorkArea.Width;
        double refH = Owner?.ActualHeight > 0 ? Owner.ActualHeight : SystemParameters.WorkArea.Height;

        Width = Math.Clamp(refW * 0.62, 620, 820);
        Height = Math.Clamp(refH * 0.72, 440, 580);

        if (Owner is not null)
        {
            Left = Owner.Left + (Owner.ActualWidth - Width) / 2.0;
            Top = Owner.Top + (Owner.ActualHeight - Height) / 2.0;
        }
    }

    private void UpdateProtocolContextVisibility()
    {
        if (ProtocolBox is null) return;
        string proto = (ProtocolBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RDP";
        bool isFolder = _node.IsContainer;
        bool isRdp = proto.Equals("RDP", StringComparison.OrdinalIgnoreCase);
        bool isCli = proto.Equals("SSH1", StringComparison.OrdinalIgnoreCase) ||
                     proto.Equals("SSH2", StringComparison.OrdinalIgnoreCase) ||
                     proto.Equals("Telnet", StringComparison.OrdinalIgnoreCase);

        HostRow.Visibility = isFolder ? Visibility.Collapsed : Visibility.Visible;
        PortRow.Visibility = Visibility.Visible;
        ExtAppRow.Visibility = isFolder ? Visibility.Collapsed : Visibility.Visible;

        SshConnectionSection.Visibility = (!isFolder && isCli) ? Visibility.Visible : Visibility.Collapsed;
        SharedFolderRdpRow.Visibility = isRdp ? Visibility.Visible : Visibility.Collapsed;

        // OOB Console applies to both CLI hosts AND CLI folders (when SSH1/SSH2/Telnet is selected)
        OobSection.Visibility = isCli ? Visibility.Visible : Visibility.Collapsed;
        CliHighlightRow.Visibility = isCli ? Visibility.Visible : Visibility.Collapsed;

        // RDP / Gateway tab appears ONLY when protocol is RDP (both for RDP folders and RDP hosts)
        NavAdvanced.Visibility = isRdp ? Visibility.Visible : Visibility.Collapsed;
        if (NavAdvanced.Visibility != Visibility.Visible && CategoryList.SelectedItem == NavAdvanced)
            NavGeneral.IsSelected = true;
    }

    private void InheritPanelCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (PanelBox is null || InheritPanelCheck is null) return;
        bool inh = _node.Parent is not null && InheritPanelCheck.IsChecked == true;
        PanelBox.IsEnabled = !inh;
        if (inh)
            PanelBox.Text = _node.Parent!.Panel ?? "General";
    }

    private void InheritCredCheck_Changed(object sender, RoutedEventArgs e) => UpdateCredentialSourceState();
    private void CredSourceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CredSourceCombo.SelectedItem is CredSourceChoice choice && choice.Kind == CredSourceKind.CreateInVault)
        {
            var beforeIds = VaultStore.Shared.Credentials.Select(c => c.Id).ToHashSet();
            var vaultWin = new VaultWindow { Owner = this };
            vaultWin.ShowDialog();

            // Refresh Vault entries in CredSourceCombo and auto-select the newly created entry if any.
            var newCred = VaultStore.Shared.Credentials.FirstOrDefault(c => !beforeIds.Contains(c.Id));
            var toRemove = CredSourceCombo.Items.OfType<CredSourceChoice>()
                .Where(x => x.Kind is CredSourceKind.VaultEntry or CredSourceKind.CreateInVault)
                .ToList();
            foreach (var item in toRemove) CredSourceCombo.Items.Remove(item);

            foreach (var cred in VaultStore.Shared.Credentials)
                CredSourceCombo.Items.Add(new CredSourceChoice(CredSourceKind.VaultEntry, cred.Id, $"🔑 {cred.Name} ({cred.Username})"));
            CredSourceCombo.Items.Add(new CredSourceChoice(CredSourceKind.CreateInVault, null, L10n.CurrentLanguage switch { AppLanguage.Polish => "➕ Nowe poświadczenie w magazynie...", AppLanguage.German => "➕ Neue Zugangsdaten im Tresor...", AppLanguage.French => "➕ Nouvel identifiant dans le coffre...", AppLanguage.Spanish => "➕ Nueva credencial en la bóveda...", _ => "➕ New credential in Vault..." }));

            if (newCred is not null)
            {
                CredSourceCombo.SelectedItem = CredSourceCombo.Items.OfType<CredSourceChoice>()
                    .FirstOrDefault(x => x.Kind == CredSourceKind.VaultEntry && x.VaultId == newCred.Id);
            }
            else
            {
                CredSourceCombo.SelectedIndex = 0;
            }
        }
        UpdateCredentialSourceState();
    }

    private void UpdateCredentialSourceState()
    {
        if (CredSourceCombo is null || CustomCredsPanel is null) return;

        bool inherited = InheritCredCheck.IsChecked == true && _node.Parent is not null;
        CredSourceCombo.IsEnabled = !inherited;

        if (inherited)
        {
            CustomCredsPanel.Visibility = Visibility.Collapsed;
            var parentVault = _node.Parent!.ResolvedVaultCredential;
            if (parentVault is not null)
            {
                VaultStatusBanner.Visibility = Visibility.Visible;
                var credMeta = Guid.TryParse(_node.Parent.CredentialId, out var pGuid)
                    ? VaultStore.Shared.Credentials.FirstOrDefault(c => c.Id == pGuid)
                    : null;
                VaultUsedLabel.Text = $"✔ {credMeta?.DisplayTitle ?? parentVault.Username}";
                VaultInheritedFromLabel.Text = $"↳ {_node.Parent.Name}";
                VaultInheritedFromLabel.Visibility = Visibility.Visible;
            }
            else
            {
                string parentUser = _node.Parent.Resolved("Username", "InheritUsername") ?? "";
                if (!string.IsNullOrEmpty(parentUser))
                {
                    VaultStatusBanner.Visibility = Visibility.Visible;
                    VaultUsedLabel.Text = $"✔ {parentUser}";
                    VaultInheritedFromLabel.Text = $"↳ {_node.Parent.Name}";
                    VaultInheritedFromLabel.Visibility = Visibility.Visible;
                }
                else
                {
                    VaultStatusBanner.Visibility = Visibility.Collapsed;
                }
            }
            return;
        }

        if (CredSourceCombo.SelectedItem is CredSourceChoice choice)
        {
            if (choice.Kind == CredSourceKind.Custom)
            {
                CustomCredsPanel.Visibility = Visibility.Visible;
                VaultStatusBanner.Visibility = Visibility.Collapsed;
            }
            else if (choice.Kind == CredSourceKind.VaultEntry)
            {
                CustomCredsPanel.Visibility = Visibility.Collapsed;
                VaultStatusBanner.Visibility = Visibility.Visible;
                VaultUsedLabel.Text = $"✔ {choice.Label}";
                VaultInheritedFromLabel.Visibility = Visibility.Collapsed;
            }
            else
            {
                CustomCredsPanel.Visibility = Visibility.Collapsed;
                VaultStatusBanner.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void OobConsoleCheck_Changed(object sender, RoutedEventArgs e) => UpdateOobPanelState();
    private void OobVaultCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateOobPanelState();

    private void UpdateOobPanelState()
    {
        if (OobFieldsPanel is null) return;
        OobFieldsPanel.Visibility = OobConsoleCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        bool usesOobVault = OobVaultCombo.SelectedItem is CredSourceChoice vc && vc.VaultId.HasValue;
        OobManualFields.Visibility = usesOobVault ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void SelectComboByPrefix(ComboBox combo, string prefix)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item &&
                item.Content?.ToString()?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true)
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PanelGeneral is null) return;
        string tag = (CategoryList.SelectedItem as ListBoxItem)?.Tag?.ToString() ?? "General";
        PanelGeneral.Visibility = tag == "General" ? Visibility.Visible : Visibility.Collapsed;
        PanelConnection.Visibility = tag == "Connection" ? Visibility.Visible : Visibility.Collapsed;
        PanelCredentials.Visibility = tag == "Credentials" ? Visibility.Visible : Visibility.Collapsed;
        PanelAppearance.Visibility = tag == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
        PanelAdvanced.Visibility = tag == "Advanced" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ProtocolBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProtocolBox.SelectedItem is ComboBoxItem item && item.Content is string proto)
        {
            if (InheritPortCheck.IsChecked != true)
            {
                int? defPort = MRNGNode.DefaultPort(proto);
                if (defPort.HasValue) PortBox.Text = defPort.Value.ToString();
            }
            UpdateProtocolContextVisibility();
        }
    }

    private void ResetSize_Click(object sender, RoutedEventArgs e) => ApplyCompactProportionalSize();

    private void InheritIconCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (IconCombo is null || InheritIconCheck is null) return;
        bool inherit = InheritIconCheck.IsChecked == true;
        IconCombo.IsEnabled = !inherit;
        // Preview icon change without mutating _node before Save is clicked.
        if (inherit && _node.Parent is not null)
        {
            HeaderIcon.Source = NodeIconCatalog.ResolveImage(_node.Parent);
        }
        else if (!inherit && IconCombo.SelectedItem is NodeIconOption opt && !string.IsNullOrWhiteSpace(opt.Key))
        {
            HeaderIcon.Source = opt.Icon;
        }
        else
        {
            HeaderIcon.Source = NodeIconCatalog.ResolveImage(_node);
        }
    }
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string newName = NameBox.Text.Trim();
        if (string.IsNullOrEmpty(newName))
        {
            DarkDialogWindow.Show(this, L10n.T("Ed_DisplayName"), "!");
            return;
        }

        _node.SetAttribute("Name", newName);
        bool saveInheritPanel = _node.Parent is not null && InheritPanelCheck.IsChecked == true;
        _node.SetAttribute("InheritPanel", saveInheritPanel ? "true" : "false");
        _node.SetAttribute("Panel", saveInheritPanel ? "" : PanelBox.Text.Trim());
        _node.SetAttribute("Descr", DescrBox.Text.Trim());
        _node.SetAttribute("ExtApp", ExtAppBox.Text.Trim());

        if (IconCombo.SelectedItem is NodeIconOption iconOpt)
            _node.SetAttribute("Icon", iconOpt.Key);

        string proto = (ProtocolBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RDP";
        _node.SetAttribute("Protocol", proto);
        _node.SetAttribute("InheritProtocol", InheritProtocolCheck.IsChecked == true ? "true" : "false");
        _node.SetAttribute("Port", PortBox.Text.Trim());
        _node.SetAttribute("InheritPort", InheritPortCheck.IsChecked == true ? "true" : "false");
        _node.SetAttribute("OpeningCommand", OpeningCmdBox.Text.Trim());

        if (!_node.IsContainer)
        {
            _node.SetAttribute("Hostname", HostBox.Text.Trim());
            string jumpId = (EnableJumpHostCheck.IsChecked == true && JumpHostCombo.SelectedItem is JumpChoice jc) ? jc.Id : "";
            _node.SetAttribute(MRNGNode.JumpConnectionAttribute, jumpId);
        }

        bool inheritCreds = InheritCredCheck.IsChecked == true;
        _node.SetAttribute(MRNGNode.InheritCredentialIdAttribute, inheritCreds ? "true" : "false");
        _node.SetAttribute("InheritUsername", inheritCreds ? "true" : "false");
        _node.SetAttribute("InheritDomain", inheritCreds ? "true" : "false");
        _node.SetAttribute("InheritPassword", inheritCreds ? "true" : "false");

        if (inheritCreds)
        {
            _node.SetAttribute(MRNGNode.CredentialIdAttribute, "");
            _node.SetAttribute("Username", "");
            _node.SetAttribute("Domain", "");
            _node.SetAttribute("Password", "");
        }
        else if (CredSourceCombo.SelectedItem is CredSourceChoice choice)
        {
            if (choice.Kind == CredSourceKind.VaultEntry && choice.VaultId.HasValue)
            {
                _node.SetAttribute(MRNGNode.CredentialIdAttribute, choice.VaultId.Value.ToString("D").ToLowerInvariant());
                _node.SetAttribute("Username", "");
                _node.SetAttribute("Domain", "");
                _node.SetAttribute("Password", "");
            }
            else if (choice.Kind == CredSourceKind.Custom)
            {
                _node.SetAttribute(MRNGNode.CredentialIdAttribute, "");
                _node.SetAttribute("Username", UserBox.Text.Trim());
                _node.SetAttribute("Domain", DomainBox.Text.Trim());
                string plainPass = PassBox.Password;
                if (string.IsNullOrEmpty(plainPass))
                {
                    _node.SetAttribute("Password", "");
                }
                else
                {
                    string? encrypted = MRNGCrypto.Encrypt(plainPass, _xmlPassword, _kdfIterations);
                    if (encrypted is null)
                    {
                        DarkDialogWindow.Show(this, L10n.CurrentLanguage switch { AppLanguage.Polish => "Błąd szyfrowania", AppLanguage.German => "Verschlüsselungsfehler", AppLanguage.French => "Erreur de chiffrement", AppLanguage.Spanish => "Error de cifrado", _ => "Encryption Error" }, L10n.CurrentLanguage switch { AppLanguage.Polish => "Nie udało się zaszyfrować hasła. Istniejące hasło nie zostało nadpisane.", AppLanguage.German => "Passwort konnte nicht verschlüsselt werden. Vorhandenes Passwort wurde nicht überschrieben.", AppLanguage.French => "Impossible de chiffrer le mot de passe. Le mot de passe existant n'a pas été écrasé.", AppLanguage.Spanish => "No se pudo cifrar la contraseña. La contraseña existente no se sobrescribió.", _ => "Could not encrypt password. Existing password was not overwritten." });
                        return;
                    }
                    _node.SetAttribute("Password", encrypted);
                }
            }
            else
            {
                _node.SetAttribute(MRNGNode.CredentialIdAttribute, "");
                _node.SetAttribute("Username", "");
                _node.SetAttribute("Domain", "");
                _node.SetAttribute("Password", "");
            }
        }

        bool oobEnabled = OobSection.Visibility == Visibility.Visible && OobConsoleCheck.IsChecked == true;
        _node.SetAttribute("NXTOOBEnabled", oobEnabled ? "true" : "false");
        _node.SetAttribute("InheritOOBConsoleMode", InheritOobCheck.IsChecked == true ? "true" : "false");
        if (oobEnabled)
        {
            if (OobVaultCombo.SelectedItem is CredSourceChoice oobVc && oobVc.VaultId.HasValue)
            {
                _node.SetAttribute("NXTOOBCredentialId", oobVc.VaultId.Value.ToString("D").ToLowerInvariant());
                _node.SetAttribute("NXTOOBUsername", "");
                _node.SetAttribute("NXTOOBPassword", "");
            }
            else
            {
                _node.SetAttribute("NXTOOBCredentialId", "");
                _node.SetAttribute("NXTOOBUsername", OobUserBox.Text.Trim());
                string oobPlain = OobPassBox.Password;
                if (string.IsNullOrEmpty(oobPlain))
                {
                    _node.SetAttribute("NXTOOBPassword", "");
                }
                else
                {
                    string? encOob = MRNGCrypto.Encrypt(oobPlain, _xmlPassword, _kdfIterations);
                    if (encOob is null)
                    {
                        DarkDialogWindow.Show(this, L10n.CurrentLanguage switch { AppLanguage.Polish => "Błąd szyfrowania", AppLanguage.German => "Verschlüsselungsfehler", AppLanguage.French => "Erreur de chiffrement", AppLanguage.Spanish => "Error de cifrado", _ => "Encryption Error" }, L10n.CurrentLanguage switch { AppLanguage.Polish => "Nie udało się zaszyfrować hasła OOB. Istniejące hasło nie zostało nadpisane.", AppLanguage.German => "OOB-Passwort konnte nicht verschlüsselt werden. Vorhandenes Passwort wurde nicht überschrieben.", AppLanguage.French => "Impossible de chiffrer le mot de passe OOB. Le mot de passe existant n'a pas été écrasé.", AppLanguage.Spanish => "No se pudo cifrar la contraseña OOB. La contraseña existente no se sobrescribió.", _ => "Could not encrypt OOB password. Existing password was not overwritten." });
                        return;
                    }
                    _node.SetAttribute("NXTOOBPassword", encOob);
                }
            }

            string oobEnablePlain = OobEnableBox.Password;
            if (string.IsNullOrEmpty(oobEnablePlain))
            {
                _node.SetAttribute("OOBEnablePassword", "");
            }
            else
            {
                string? encEnable = MRNGCrypto.Encrypt(oobEnablePlain, _xmlPassword, _kdfIterations);
                if (encEnable is null)
                {
                    DarkDialogWindow.Show(this, L10n.CurrentLanguage switch { AppLanguage.Polish => "Błąd szyfrowania", AppLanguage.German => "Verschlüsselungsfehler", AppLanguage.French => "Erreur de chiffrement", AppLanguage.Spanish => "Error de cifrado", _ => "Encryption Error" }, L10n.CurrentLanguage switch { AppLanguage.Polish => "Nie udało się zaszyfrować hasła enable OOB. Istniejące hasło nie zostało nadpisane.", AppLanguage.German => "OOB-Enable-Passwort konnte nicht verschlüsselt werden. Vorhandenes Passwort wurde nicht überschrieben.", AppLanguage.French => "Impossible de chiffrer le mot de passe enable OOB. Le mot de passe existant n'a pas été écrasé.", AppLanguage.Spanish => "No se pudo cifrar la contraseña enable OOB. La contraseña existente no se sobrescribió.", _ => "Could not encrypt OOB enable password. Existing password was not overwritten." });
                    return;
                }
                _node.SetAttribute("OOBEnablePassword", encEnable);
            }
        }

        string gwUsage = (GatewayUsageCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Never";
        _node.SetAttribute("RDGatewayUsageMethod", gwUsage);
        _node.SetAttribute("RDGatewayHostname", GatewayHostBox.Text.Trim());
        _node.SetAttribute("InheritRDGatewayUsageMethod", InheritGatewayCheck.IsChecked == true ? "true" : "false");

        string authText = (AuthLevelCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "WarnOnFailedAuth";
        string authCode = authText.Split(' ')[0];
        _node.SetAttribute("RDPAuthenticationLevel", authCode);

        _node.SetAttribute("AutomaticResize", AutoResizeCheck.IsChecked == true ? "true" : "false");
        _node.SetAttribute("RedirectDiskDrives", RedirectDrivesCheck.IsChecked == true ? "true" : "false");
        _node.SetAttribute("RedirectPrinters", RedirectPrintersCheck.IsChecked == true ? "true" : "false");
        if (_node.ProtocolType.Equals("RDP", StringComparison.OrdinalIgnoreCase))
        {
            string sharePath = SharedFolderBox.Text.Trim();
            _node.SetAttribute("RedirectDiskDrivesCustom", sharePath);
        }
        _node.SetAttribute("ConnectToConsole", ConsoleSessionCheck.IsChecked == true ? "true" : "false");

        if (_node.IsContainer)
            _node.PropagateVaultInheritanceToChildren();

        if (InheritIconCheck is not null)
        {
            if (InheritIconCheck.IsChecked == true)
            {
                _node.Attributes["InheritIcon"] = "true";
                _node.Attributes.Remove("Icon");
            }
            else
            {
                _node.Attributes["InheritIcon"] = "false";
            }
        }
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void BrowseNodeSharedFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose Shared Folder for RDP (\\\\tsclient)"
        };
        if (dlg.ShowDialog() == true)
        {
            SharedFolderBox.Text = dlg.FolderName;
            if (InheritSharedFolderCheck.IsChecked == true)
                InheritSharedFolderCheck.IsChecked = false;
        }
    }

    private void ClearNodeSharedFolder_Click(object sender, RoutedEventArgs e)
    {
        SharedFolderBox.Text = "";
    }

    private void InheritSharedFolderCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (SharedFolderBox is null) return;
        bool inherit = InheritSharedFolderCheck.IsChecked == true;
        SharedFolderBox.IsEnabled = !inherit;
        BrowseNodeSharedFolderBtn.IsEnabled = !inherit;
        ClearNodeSharedFolderBtn.IsEnabled = !inherit;
        if (inherit && _node.Parent is not null)
        {
            SharedFolderBox.Text = _node.Parent.RedirectDiskDrivesCustom;
        }
    }

    private void ApplyNodeEditorExtraLocalization()
    {

        static System.Windows.Controls.TextBlock WrapText(string text) => new()
        {
            Text = text,
            TextWrapping = System.Windows.TextWrapping.Wrap,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
        static string Tr(string pl, string en, string de, string fr, string es) =>
            L10n.CurrentLanguage switch
            {
                AppLanguage.Polish => pl,
                AppLanguage.German => de,
                AppLanguage.French => fr,
                AppLanguage.Spanish => es,
                _ => en
            };

        if (SharedFolderLabel is not null)
            SharedFolderLabel.Text = Tr("Udostępniony folder (RDP)", "Shared folder (RDP)", "Freigegebener Ordner (RDP)", "Dossier partagé (RDP)", "Carpeta compartida (RDP)");
        if (BrowseNodeSharedFolderBtn is not null)
            BrowseNodeSharedFolderBtn.Content = Tr("Przeglądaj...", "Browse...", "Durchsuchen...", "Parcourir...", "Examinar...");
        if (JumpHostSectionTitle is not null)
            JumpHostSectionTitle.Text = Tr("Host przesiadkowy SSH i polecenie startowe", "SSH Jump Host & Startup Command", "SSH-Jump-Host & Startbefehl", "Hôte de rebond SSH et commande de démarrage", "Host de salto SSH y comando de inicio");
        if (EnableJumpHostCheck is not null)
            EnableJumpHostCheck.Content = WrapText(Tr("Połącz przez host przesiadkowy SSH (Bastion)", "Connect via SSH Jump Host (Bastion)", "Über SSH-Jump-Host (Bastion) verbinden", "Se connecter via un hôte de rebond SSH (Bastion)", "Conectar mediante host de salto SSH (Bastión)"));
        if (OobSectionTitle is not null)
            OobSectionTitle.Text = Tr("Konsola OOB (dwuetapowe logowanie do przełącznika)", "OOB Console (Two-Stage Switch Authentication)", "OOB-Konsole (zweistufige Switch-Authentifizierung)", "Console OOB (authentification switch en deux étapes)", "Consola OOB (autenticación de switch en dos pasos)");
        if (OobModeLabel is not null)
            OobModeLabel.Text = Tr("Tryb konsoli OOB", "OOB Console Mode", "OOB-Konsolenmodus", "Mode console OOB", "Modo consola OOB");
        if (OobConsoleCheck is not null)
            OobConsoleCheck.Content = WrapText(Tr("Wyślij Enter po zalogowaniu i uwierzytelnij się do przełącznika", "Send Enter after login and authenticate to switch", "Nach Anmeldung Enter senden und am Switch authentifizieren", "Envoyer Entrée après connexion et s'authentifier sur le switch", "Enviar Enter tras iniciar sesión y autenticar en el switch"));
        if (NodeIconLabel is not null)
            NodeIconLabel.Text = Tr("Ikona węzła", "Node Icon", "Knotensymbol", "Icône du nœud", "Icono del nodo");
        if (InheritIconCheck is not null)
            InheritIconCheck.Content = WrapText(Tr("Dziedzicz ikonę z folderu nadrzędnego", "Inherit icon from parent folder", "Symbol vom übergeordneten Ordner erben", "Hériter l'icône du dossier parent", "Heredar icono de la carpeta principal"));

        if (InheritPanelCheck is not null)
            InheritPanelCheck.Content = Tr("Dziedzicz", "Inherit", "Erben", "Hériter", "Heredar");
        if (InheritProtocolCheck is not null)
            InheritProtocolCheck.Content = Tr("Dziedzicz", "Inherit", "Erben", "Hériter", "Heredar");
        if (InheritPortCheck is not null)
            InheritPortCheck.Content = Tr("Dziedzicz", "Inherit", "Erben", "Hériter", "Heredar");
        if (InheritSharedFolderCheck is not null)
            InheritSharedFolderCheck.Content = Tr("Dziedzicz", "Inherit", "Erben", "Hériter", "Heredar");
        if (InheritCredCheck is not null)
            InheritCredCheck.Content = Tr("Dziedzicz", "Inherit", "Erben", "Hériter", "Heredar");
        if (InheritOobCheck is not null)
            InheritOobCheck.Content = Tr("Dziedzicz", "Inherit", "Erben", "Hériter", "Heredar");
        if (InheritGatewayCheck is not null)
            InheritGatewayCheck.Content = Tr("Dziedzicz", "Inherit", "Erben", "Hériter", "Heredar");
        if (CliHighlightLabel is not null)
            CliHighlightLabel.Text = Tr("Kolorowanie CLI", "CLI Highlighting", "CLI-Hervorhebung", "Coloration CLI", "Resaltado CLI");
        if (SyntaxHighlightCheck is not null)
            SyntaxHighlightCheck.Content = WrapText(Tr("Podświetlaj adresy IPv4, interfejsy i stany portów", "Highlight IPv4 addresses, interfaces, and port states", "IPv4-Adressen, Schnittstellen und Portstatus hervorheben", "Surligner les adresses IPv4, interfaces et états des ports", "Resaltar direcciones IPv4, interfaces y estados de puerto"));
        if (RdGatewayUsageLabel is not null)
            RdGatewayUsageLabel.Text = Tr("Użycie bramy RD", "RD Gateway Usage", "RD-Gateway-Nutzung", "Utilisation de la passerelle RD", "Uso de puerta de enlace RD");
        if (RdgNeverItem is not null)
            RdgNeverItem.Content = Tr("Nigdy", "Never", "Nie", "Jamais", "Nunca");
        if (RdgAlwaysItem is not null)
            RdgAlwaysItem.Content = Tr("Zawsze", "Always", "Immer", "Toujours", "Siempre");
        if (RdgDetectItem is not null)
            RdgDetectItem.Content = Tr("Wykryj", "Detect", "Erkennen", "Détecter", "Detectar");
        if (RdGatewayHostLabel is not null)
            RdGatewayHostLabel.Text = Tr("Host bramy RD", "RD Gateway Host", "RD-Gateway-Host", "Hôte de la passerelle RD", "Host de puerta de enlace RD");
        if (NlaAuthLevelLabel is not null)
            NlaAuthLevelLabel.Text = Tr("Poziom uwierzytelniania NLA", "NLA Auth Level", "NLA-Authentifizierungsstufe", "Niveau d'authentification NLA", "Nivel de autenticación NLA");
        if (RdpRedirSectionTitle is not null)
            RdpRedirSectionTitle.Text = Tr("Przekierowania RDP i wyświetlanie", "RDP Redirections & Display", "RDP-Umleitungen & Anzeige", "Redirections RDP et affichage", "Redirecciones RDP y pantalla");
        if (AutoResizeCheck is not null)
            AutoResizeCheck.Content = WrapText(Tr("Dynamicznie dopasuj pulpit zdalny do rozmiaru karty", "Dynamically resize remote desktop to tab size", "Remotedesktop dynamisch an Tab-Größe anpassen", "Redimensionner dynamiquement le bureau distant à la taille de l'onglet", "Redimensionar dinámicamente el escritorio remoto al tamaño de la pestaña"));
        if (RedirectDrivesCheck is not null)
            RedirectDrivesCheck.Content = WrapText(Tr("Przekieruj lokalne dyski do sesji zdalnej", "Redirect local disk drives to remote session", "Lokale Laufwerke in die Remotesitzung umleiten", "Rediriger les lecteurs de disque locaux vers la session distante", "Redirigir unidades de disco locales a la sesión remota"));
        if (RedirectPrintersCheck is not null)
            RedirectPrintersCheck.Content = WrapText(Tr("Przekieruj lokalne drukarki", "Redirect local printers", "Lokale Drucker umleiten", "Rediriger les imprimantes locales", "Redirigir impresoras locales"));
        if (ConsoleSessionCheck is not null)
            ConsoleSessionCheck.Content = WrapText(Tr("Połącz z sesją konsoli / administratora (/admin)", "Connect to console / admin session (/admin)", "Mit Konsolen-/Adminsitzung verbinden (/admin)", "Se connecter à la session console / admin (/admin)", "Conectar a la sesión de consola / administrador (/admin)"));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    private void ResizeWindowEdge(int direction)
    {
        if (ResizeMode != System.Windows.ResizeMode.CanResize || WindowState != System.Windows.WindowState.Normal)
            return;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        ReleaseCapture();
        SendMessage(hwnd, 0x0112, (IntPtr)(0xF000 + direction), IntPtr.Zero);
    }

    private void ResizeLeft_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; ResizeWindowEdge(1); }
    private void ResizeRight_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; ResizeWindowEdge(2); }
    private void ResizeTop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; ResizeWindowEdge(3); }
    private void ResizeTopLeft_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; ResizeWindowEdge(4); }
    private void ResizeTopRight_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; ResizeWindowEdge(5); }
    private void ResizeBottom_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; ResizeWindowEdge(6); }
    private void ResizeBottomLeft_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; ResizeWindowEdge(7); }
    private void ResizeBottomRight_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; ResizeWindowEdge(8); }
}


