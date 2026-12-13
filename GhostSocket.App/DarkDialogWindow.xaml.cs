using System.Windows;
using System.Windows.Input;
using GhostSocket.App.Services;
using Wpf.Ui.Controls;

namespace GhostSocket.App;

public enum DarkDialogButtons
{
    Ok,
    YesNo,
    YesNoCancel
}

public enum DarkDialogResult
{
    Cancel,
    No,
    Yes
}

public partial class DarkDialogWindow : FluentWindow
{
    public DarkDialogResult Result { get; private set; } = DarkDialogResult.Cancel;

    public DarkDialogWindow(string title, string message, DarkDialogButtons buttons)
    {
        InitializeComponent();
        Title = title;
        DialogTitleBar.Title = title;
        MessageLabel.Text = message;

        if (buttons == DarkDialogButtons.Ok)
        {
            YesBtn.Content = L10n.T("Btn_Ok");
        }
        else if (buttons == DarkDialogButtons.YesNo)
        {
            YesBtn.Content = L10n.T("Btn_Yes");
            NoBtn.Content = L10n.T("Btn_No");
            NoBtn.Visibility = Visibility.Visible;
        }
        else if (buttons == DarkDialogButtons.YesNoCancel)
        {
            YesBtn.Content = L10n.T("Btn_Yes");
            NoBtn.Content = L10n.T("Btn_No");
            CancelBtn.Content = L10n.T("Btn_Cancel");
            NoBtn.Visibility = Visibility.Visible;
            CancelBtn.Visibility = Visibility.Visible;
        }

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Result = DarkDialogResult.Cancel;
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                Result = DarkDialogResult.Yes;
                Close();
                e.Handled = true;
            }
        };
    }

    public static DarkDialogResult Show(Window? owner, string title, string message, DarkDialogButtons buttons = DarkDialogButtons.Ok)
    {
        var dlg = new DarkDialogWindow(title, message, buttons);
        if (owner is not null && owner.IsLoaded)
            dlg.Owner = owner;
        dlg.ShowDialog();
        return dlg.Result;
    }

    private void Yes_Click(object sender, RoutedEventArgs e)
    {
        Result = DarkDialogResult.Yes;
        Close();
    }

    private void No_Click(object sender, RoutedEventArgs e)
    {
        Result = DarkDialogResult.No;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Result = DarkDialogResult.Cancel;
        Close();
    }
}
