using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GhostSocket.Core;
using Wpf.Ui.Controls;

namespace GhostSocket.App;

public partial class VaultWindow : FluentWindow
{
    private Guid? _editingId;

    private sealed record CredListItem(VaultCredential Cred)
    {
        public override string ToString() => Cred.DisplayTitle;
    }

    public VaultWindow()
    {
        InitializeComponent();
        Width = Math.Max(720, SystemParameters.WorkArea.Width * 0.48);
        Height = Math.Max(480, SystemParameters.WorkArea.Height * 0.52);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
        RefreshState();
    }

    private void RefreshState()
    {
        var vault = VaultStore.Shared;
        if (vault.IsLocked)
        {
            VaultStatusTitle.Text = "🔒 Vault Locked";
            VaultStatusSub.Text = "Protected by Master Password AES-256-GCM + Windows DPAPI";
            LockUnlockBtn.Visibility = Visibility.Collapsed;
            MasterPassBtn.Visibility = Visibility.Collapsed;
            UnlockPanel.Visibility = Visibility.Visible;
            VaultContentGrid.Visibility = Visibility.Collapsed;
            return;
        }

        UnlockPanel.Visibility = Visibility.Collapsed;
        VaultContentGrid.Visibility = Visibility.Visible;
        VaultStatusTitle.Text = "🔓 Vault Unlocked";
        VaultStatusSub.Text = vault.HasMasterPassword
            ? "Dual protection: Windows DPAPI + Master Password (PBKDF2-SHA256 210k)"
            : "Protected by Windows DPAPI (Current Windows user account)";

        LockUnlockBtn.Visibility = vault.HasMasterPassword ? Visibility.Visible : Visibility.Collapsed;
        MasterPassBtn.Visibility = Visibility.Visible;
        MasterPassBtn.Content = vault.HasMasterPassword ? "Remove Master Password" : "Set Master Password";

        CredList.Items.Clear();
        foreach (var c in vault.Credentials)
        {
            CredList.Items.Add(new CredListItem(c));
        }

        if (CredList.Items.Count > 0)
            CredList.SelectedIndex = 0;
        else
            ClearForm();
    }

    private void ClearForm()
    {
        _editingId = null;
        CredNameBox.Text = "";
        CredUserBox.Text = "";
        CredDomainBox.Text = "";
        CredPassBox.Password = "";
        DeleteCredBtn.IsEnabled = false;
    }

    private void CredList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CredList.SelectedItem is CredListItem item)
        {
            _editingId = item.Cred.Id;
            CredNameBox.Text = item.Cred.Name;
            CredUserBox.Text = item.Cred.Username;
            CredDomainBox.Text = item.Cred.Domain;
            CredPassBox.Password = item.Cred.Password;
            DeleteCredBtn.IsEnabled = true;
        }
    }

    private void NewCred_Click(object sender, RoutedEventArgs e)
    {
        CredList.SelectedIndex = -1;
        ClearForm();
        CredNameBox.Focus();
    }

    private void SaveCred_Click(object sender, RoutedEventArgs e)
    {
        string name = CredNameBox.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            System.Windows.MessageBox.Show("Please enter an entry name.", "Credential Vault");
            return;
        }

        var item = new VaultCredential
        {
            Id = _editingId ?? Guid.NewGuid(),
            Name = name,
            Username = CredUserBox.Text.Trim(),
            Domain = CredDomainBox.Text.Trim(),
            Password = CredPassBox.Password
        };
        VaultStore.Shared.Upsert(item);
        RefreshState();
    }

    private void DeleteCred_Click(object sender, RoutedEventArgs e)
    {
        if (_editingId.HasValue)
        {
            VaultStore.Shared.Delete(_editingId.Value);
            RefreshState();
        }
    }

    private void LockUnlock_Click(object sender, RoutedEventArgs e)
    {
        VaultStore.Shared.Lock();
        RefreshState();
    }

    private void DoUnlock_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            VaultStore.Shared.Unlock(UnlockPassBox.Password);
            UnlockPassBox.Password = "";
            RefreshState();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "Unlock Failed", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private void MasterPass_Click(object sender, RoutedEventArgs e)
    {
        var vault = VaultStore.Shared;
        var prompt = new PasswordPromptWindow(
            "Vault Master Password",
            vault.HasMasterPassword
                ? "Enter current master password to remove it:"
                : "Set a new master password for the Credential Vault:")
        {
            Owner = this
        };

        if (prompt.ShowDialog() != true || string.IsNullOrEmpty(prompt.EnteredPassword)) return;

        try
        {
            if (vault.HasMasterPassword)
                vault.RemoveMasterPassword(prompt.EnteredPassword);
            else
                vault.SetMasterPassword(prompt.EnteredPassword);
            RefreshState();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "Credential Vault", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    private async void WindowsHelloUnlock_Click(object sender, RoutedEventArgs e)
    {
        if (WindowsHelloUnlockBtn is not null) WindowsHelloUnlockBtn.IsEnabled = false;
        try
        {
            var result = await GhostSocket.App.Services.WindowsHelloService.RequestVerificationAsync("Unlock GhostSocket Credential Vault");
            if (result.Status == GhostSocket.App.Services.WindowsHelloStatus.Verified)
            {
                if (UnlockPanel is not null) UnlockPanel.Visibility = Visibility.Collapsed;
                if (VaultStatusTitle is not null) VaultStatusTitle.Text = "Vault Unlocked (Windows Hello)";
            }
            else
            {
                DarkDialogWindow.Show(this, "Windows Hello", result.Message);
            }
        }
        finally
        {
            if (WindowsHelloUnlockBtn is not null) WindowsHelloUnlockBtn.IsEnabled = true;
        }
    }
}