using System.Windows;
using System.Windows.Input;
using GhostSocket.App.Services;
using Wpf.Ui.Controls;

namespace GhostSocket.App;

public partial class PasswordPromptWindow : FluentWindow
{
    public string EnteredPassword { get; private set; } = "";

    public PasswordPromptWindow(string title, string message)
    {
        InitializeComponent();
        Title = title;
        WindowTitleBar.Title = title;
        PromptLabel.Text = message;
        SecretBox.PlaceholderText = L10n.T("Pass_Placeholder");
        CancelBtn.Content = L10n.T("Btn_Cancel");
        UnlockBtn.Content = L10n.T("Pass_Unlock");
        Loaded += (_, _) => SecretBox.Focus();
    }

    private void SecretBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Ok_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Cancel_Click(sender, e);
            e.Handled = true;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        EnteredPassword = SecretBox.Password;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
