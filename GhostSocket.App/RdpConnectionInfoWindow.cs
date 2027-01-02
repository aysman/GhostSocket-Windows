using System;
using GhostSocket.App.Services;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GhostSocket.App;

public sealed record RdpConnectionInfoSnapshot(
    string Endpoint,
    string State,
    string Resolution,
    int ColorDepth,
    string Codec,
    string ActiveChannels,
    double RttMs,
    double BaseRttMs,
    double BandwidthMbps,
    double RenderFps,
    long BytesInPerSec,
    long BytesOutPerSec,
    long InPackets,
    long OutPackets,
    string CertificateStatus,
    string CertificateSha256,
    string Gateway,
    string KeyboardLayoutId,
    TimeSpan SessionDuration);

public sealed class RdpConnectionInfoWindow : Window
{
    private readonly Func<RdpConnectionInfoSnapshot> _snapshotProvider;
    private readonly System.Windows.Controls.TextBox _textBox;
    private readonly DispatcherTimer _timer;
    private RdpConnectionInfoSnapshot? _lastSnapshot;

    public RdpConnectionInfoWindow(Func<RdpConnectionInfoSnapshot> snapshotProvider)
    {
        _snapshotProvider = snapshotProvider ?? throw new ArgumentNullException(nameof(snapshotProvider));

        Title = "RDP Connection Info";
        Width = 520;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;

        var root = new DockPanel { Margin = new Thickness(12) };

        var buttonPanel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var copyBtn = new System.Windows.Controls.Button
        {
            Content = "Kopiuj",
            Padding = new Thickness(14, 5, 14, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        copyBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_textBox?.Text))
                System.Windows.Clipboard.SetText(_textBox.Text);
        };

        var closeBtn = new System.Windows.Controls.Button
        {
            Content = "Zamknij",
            Padding = new Thickness(14, 5, 14, 5),
            IsCancel = true
        };
        closeBtn.Click += (_, _) => Close();

        buttonPanel.Children.Add(copyBtn);
        buttonPanel.Children.Add(closeBtn);
        DockPanel.SetDock(buttonPanel, Dock.Bottom);
        root.Children.Add(buttonPanel);

        _textBox = new System.Windows.Controls.TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 12,
            Padding = new Thickness(8)
        };
        root.Children.Add(_textBox);

        Content = root;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();

        Loaded += (_, _) =>
        {
            Refresh();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    public void Refresh()
    {
        try
        {
            var s = _snapshotProvider();
            _lastSnapshot = s;
            var sb = new StringBuilder();
            sb.AppendLine($"Endpoint:          {s.Endpoint}");
            sb.AppendLine($"State:             {s.State}");
            sb.AppendLine($"Session duration:  {s.SessionDuration:hh\\:mm\\:ss}");
            sb.AppendLine($"Resolution:        {s.Resolution} ({s.ColorDepth}-bit)");
            sb.AppendLine($"Codec:             {s.Codec}");
            sb.AppendLine($"Active channels:   {s.ActiveChannels}");
            sb.AppendLine($"RTT (avg / base):  {s.RttMs:F1} ms / {s.BaseRttMs:F1} ms");
            sb.AppendLine($"Bandwidth:         {s.BandwidthMbps:F2} Mbps");
            sb.AppendLine($"Render FPS:        {s.RenderFps:F1}");
            sb.AppendLine($"Throughput (B/s):  in {s.BytesInPerSec:N0} / out {s.BytesOutPerSec:N0}");
            sb.AppendLine($"Packets:           in {s.InPackets:N0} / out {s.OutPackets:N0}");
            sb.AppendLine($"Certificate:       {s.CertificateStatus}");
            sb.AppendLine($"Cert SHA-256:      {s.CertificateSha256}");
            sb.AppendLine($"Gateway:           {(string.IsNullOrWhiteSpace(s.Gateway) ? "(direct)" : s.Gateway)}");
            sb.AppendLine($"Keyboard KLID:     {s.KeyboardLayoutId}");
            _textBox.Text = sb.ToString();
        }
        catch (Exception ex)
        {
            _textBox.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => $"Błąd odświeżania diagnostyki RDP: {ex.Message}", AppLanguage.German => $"Fehler beim Aktualisieren der RDP-Diagnose: {ex.Message}", AppLanguage.French => $"Erreur lors de l'actualisation du diagnostic RDP : {ex.Message}", AppLanguage.Spanish => $"Error al actualizar el diagnóstico RDP: {ex.Message}", _ => $"RDP diagnostics refresh error: {ex.Message}" };
        }
    }
}