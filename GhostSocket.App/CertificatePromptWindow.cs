using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using GhostSocket.App.Services;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace GhostSocket.App;

public enum CertificateDecision
{
    Reject,
    ConnectOnce,
    TrustAlways
}

public sealed class CertificatePromptWindow : FluentWindow
{
    public CertificateDecision Decision { get; private set; } = CertificateDecision.Reject;

    private CertificatePromptWindow(
        string title,
        string heading,
        string summary,
        bool isWarning,
        IReadOnlyList<(string Label, string Value, bool Monospace)> details)
    {
        Title = title;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        MinWidth = 480;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ExtendsContentIntoTitleBar = true;
        WindowBackdropType = WindowBackdropType.Mica;

        var accent = isWarning
            ? Color.FromRgb(239, 68, 68)
            : Color.FromRgb(245, 158, 11);

        var root = new StackPanel { Margin = new Thickness(24, 38, 24, 20) };

        root.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = heading,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = new System.Windows.Media.SolidColorBrush(accent),
            Margin = new Thickness(0, 0, 0, 6)
        });

        root.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = summary,
            FontSize = 12.5,
            Foreground = new System.Windows.Media.SolidColorBrush(Color.FromRgb(203, 213, 225)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });

        var card = new Border
        {
            Background = new System.Windows.Media.SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            BorderBrush = new System.Windows.Media.SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 18)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (int i = 0; i < details.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var (label, value, mono) = details[i];

            var lbl = new System.Windows.Controls.TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = new System.Windows.Media.SolidColorBrush(Color.FromRgb(148, 163, 184)),
                Margin = new Thickness(0, i == 0 ? 0 : 7, 10, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetRow(lbl, i);
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            var val = new System.Windows.Controls.TextBox
            {
                Text = value,
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = new System.Windows.Media.SolidColorBrush(Color.FromRgb(248, 250, 252)),
                FontSize = mono ? 11.5 : 12,
                FontFamily = mono ? new FontFamily("Cascadia Code, Consolas, Courier New") : FontFamily,
                TextWrapping = TextWrapping.Wrap,
                Padding = new Thickness(0),
                Margin = new Thickness(0, i == 0 ? 0 : 7, 0, 0)
            };
            Grid.SetRow(val, i);
            Grid.SetColumn(val, 1);
            grid.Children.Add(val);
        }

        card.Child = grid;
        root.Children.Add(card);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var rejectBtn = new System.Windows.Controls.Button
        {
            Content = L10n.CurrentLanguage switch
            {
                AppLanguage.Polish => "Odrzuć połączenie",
                AppLanguage.German => "Verbindung ablehnen",
                AppLanguage.French => "Refuser la connexion",
                AppLanguage.Spanish => "Rechazar conexión",
                _ => "Reject connection"
            },
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        rejectBtn.Click += (_, _) => { Decision = CertificateDecision.Reject; Close(); };

        var onceBtn = new System.Windows.Controls.Button
        {
            Content = L10n.CurrentLanguage switch
            {
                AppLanguage.Polish => "Połącz",
                AppLanguage.German => "Verbinden",
                AppLanguage.French => "Connecter",
                AppLanguage.Spanish => "Conectar",
                _ => "Connect"
            },
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        onceBtn.Click += (_, _) => { Decision = CertificateDecision.ConnectOnce; Close(); };

        var trustBtn = new System.Windows.Controls.Button
        {
            Content = L10n.CurrentLanguage switch
            {
                AppLanguage.Polish => "Zaufaj i nie pytaj ponownie",
                AppLanguage.German => "Vertrauen und nicht erneut fragen",
                AppLanguage.French => "Faire confiance et ne plus demander",
                AppLanguage.Spanish => "Confiar y no volver a preguntar",
                _ => "Trust and don't ask again"
            },
            Padding = new Thickness(14, 7, 14, 7),
            Background = new System.Windows.Media.SolidColorBrush(Color.FromRgb(37, 99, 235)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        trustBtn.Click += (_, _) => { Decision = CertificateDecision.TrustAlways; Close(); };

        buttons.Children.Add(rejectBtn);
        buttons.Children.Add(onceBtn);
        buttons.Children.Add(trustBtn);
        root.Children.Add(buttons);

        Content = root;
    }

    public static CertificateDecision Show(
        Window? owner,
        string title,
        string heading,
        string summary,
        bool isWarning,
        IReadOnlyList<(string Label, string Value, bool Monospace)> details)
    {
        var win = new CertificatePromptWindow(title, heading, summary, isWarning, details);
        if (owner is not null && owner.IsVisible)
            win.Owner = owner;
        win.ShowDialog();
        return win.Decision;
    }
}