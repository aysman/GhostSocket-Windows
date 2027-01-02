using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GhostSocket.App.Services;
using GhostSocket.Core;
using Brush = System.Windows.Media.Brush;
using Image = System.Windows.Controls.Image;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace GhostSocket.App.Controls;

public sealed class FreeRdpSessionView : Grid, IDisposable
{
    private readonly MRNGNode _node;
    private readonly RDPSessionSpec _spec;
    private readonly FreeRdpSessionHost _host;
    private readonly Image _image;
    private readonly Border _overlayBanner;
    private readonly TextBlock _overlayTitle;
    private readonly TextBlock _overlayDetail;
    private readonly DispatcherTimer _resizeTimer;

    private WriteableBitmap? _bitmap;
    private readonly object _frameLock = new();
    private byte[]? _stagingBuffer;
    private int _frameWidth;
    private int _frameHeight;
    private int _frameStride;
    private bool _frameDirty;
    private bool _connectAttempted;
    private int _pendingWidth;
    private int _pendingHeight;

    public event Action<string>? StatusChanged;
    public event Action<string>? SessionDisconnected;

    public FreeRdpSessionView(MRNGNode node, RDPSessionSpec spec)
    {
        _node = node;
        _spec = spec;
        _host = new FreeRdpSessionHost();
        Background = ThemeBrushes.Rgb(18, 20, 26);
        Focusable = true;
        ClipToBounds = true;

        _image = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = true
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.Linear);

        _overlayTitle = new TextBlock
        {
            Text = Tr(
                $"Connecting to {_spec.Hostname}:{Port}...",
                $"Łączenie z {_spec.Hostname}:{Port}...",
                $"Verbinde mit {_spec.Hostname}:{Port}...",
                $"Connexion à {_spec.Hostname}:{Port}...",
                $"Conectando a {_spec.Hostname}:{Port}..."),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrushes.Rgb(248, 250, 252),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };

        _overlayDetail = new TextBlock
        {
            Text = Tr(
                "Initializing FreeRDP 3 session...",
                "Inicjalizacja sesji FreeRDP 3...",
                "FreeRDP 3-Sitzung wird initialisiert...",
                "Initialisation de la session FreeRDP 3...",
                "Iniciando sesión FreeRDP 3..."),
            FontSize = 12,
            Foreground = ThemeBrushes.Rgb(148, 163, 184),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 6, 0, 14)
        };

        var reconnectBtn = new System.Windows.Controls.Button
        {
            Content = Tr("Reconnect RDP", "Połącz ponownie RDP", "RDP neu verbinden", "Reconnecter RDP", "Reconectar RDP"),
            Padding = new Thickness(14, 6, 14, 6),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        reconnectBtn.Click += async (_, _) =>
        {
            _connectAttempted = false;
            await ConnectAsync();
        };

        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            MaxWidth = 560
        };
        stack.Children.Add(_overlayTitle);
        stack.Children.Add(_overlayDetail);
        stack.Children.Add(reconnectBtn);

        _overlayBanner = new Border
        {
            Background = ThemeBrushes.Argb(235, 18, 20, 26),
            Padding = new Thickness(24),
            Child = stack,
            Visibility = Visibility.Visible
        };

        Children.Add(_image);
        Children.Add(_overlayBanner);

        _resizeTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _resizeTimer.Tick += async (_, _) =>
        {
            _resizeTimer.Stop();
            if (_host.IsConnected && _pendingWidth >= 640 && _pendingHeight >= 480)
                await _host.ResizeAsync(_pendingWidth, _pendingHeight);
        };

        WireHostEvents();
        WireInputEvents();

        Loaded += async (_, _) =>
        {
            if (_connectAttempted) return;
            await ConnectAsync();
        };
        SizeChanged += OnViewSizeChanged;
    }

    private int Port => _spec.Port > 0 ? _spec.Port : 3389;

    private static string Tr(string en, string pl, string de, string fr, string es) =>
        L10n.CurrentLanguage switch
        {
            AppLanguage.Polish => pl,
            AppLanguage.German => de,
            AppLanguage.French => fr,
            AppLanguage.Spanish => es,
            _ => en
        };

    private void WireHostEvents()
    {
        _host.StatusMessage += (_, msg) =>
            Dispatcher.BeginInvoke(() => StatusChanged?.Invoke(msg));

        _host.StateChanged += (_, state) =>
            Dispatcher.BeginInvoke(() =>
            {
                if (state == RdpSessionState.Connected)
                {
                    _overlayBanner.Visibility = Visibility.Collapsed;
                    _image.Focus();
                }
                else if (state == RdpSessionState.Reconnecting)
                {
                    _overlayTitle.Text = Tr(
                        $"Reconnecting to {_spec.Hostname}:{Port}...",
                        $"Ponowne łączenie z {_spec.Hostname}:{Port}...",
                        $"Verbindung zu {_spec.Hostname}:{Port} wird wiederhergestellt...",
                        $"Reconnexion à {_spec.Hostname}:{Port}...",
                        $"Reconectando a {_spec.Hostname}:{Port}...");
                    _overlayBanner.Visibility = Visibility.Visible;
                }
            });

        _host.ErrorOccurred += (_, ex) =>
            Dispatcher.BeginInvoke(() =>
            {
                _overlayTitle.Text = Tr(
                    $"RDP Connection Failed ({_spec.Hostname})",
                    $"Połączenie RDP nie powiodło się ({_spec.Hostname})",
                    $"RDP-Verbindung fehlgeschlagen ({_spec.Hostname})",
                    $"Échec de la connexion RDP ({_spec.Hostname})",
                    $"Error de conexión RDP ({_spec.Hostname})");
                _overlayDetail.Text = ex.Message;
                _overlayBanner.Visibility = Visibility.Visible;
                SessionDisconnected?.Invoke(ex.Message);
            });

        _host.FrameReceived += frame =>
        {
            int bytesNeeded = frame.Stride * frame.Height;
            lock (_frameLock)
            {
                if (_stagingBuffer is null || _stagingBuffer.Length < bytesNeeded)
                    _stagingBuffer = new byte[bytesNeeded];

                System.Runtime.InteropServices.Marshal.Copy(frame.BgraPointer, _stagingBuffer, 0, bytesNeeded);
                _frameWidth = frame.Width;
                _frameHeight = frame.Height;
                _frameStride = frame.Stride;
                _frameDirty = true;
            }
            Dispatcher.BeginInvoke(DispatcherPriority.Render, PresentFrame);
        };

        _host.CertificatePromptHandler = args =>
        {
            return Dispatcher.Invoke(() =>
            {
                var owner = Window.GetWindow(this);
                var fields = new List<(string, string, bool)>
                {
                    ("Host", $"{args.Host}:{args.Port}", false),
                    (Tr("Name (CN)", "Nazwa (CN)", "Name (CN)", "Nom (CN)", "Nombre (CN)"), args.CommonName, false),
                    (Tr("Issuer", "Wystawca", "Aussteller", "Émetteur", "Emisor"), args.Issuer, false)
                };
                if (args.IsChanged && !string.IsNullOrEmpty(args.OldFingerprint))
                {
                    fields.Add((Tr("Previous SHA-256", "Poprzedni SHA-256", "Vorheriger SHA-256", "SHA-256 précédent", "SHA-256 anterior"), args.OldFingerprint, true));
                    fields.Add((Tr("New SHA-256", "Nowy SHA-256", "Neuer SHA-256", "Nouveau SHA-256", "Nuevo SHA-256"), args.Fingerprint, true));
                }
                else
                {
                    fields.Add(("SHA-256", args.Fingerprint, true));
                }

                return CertificatePromptWindow.Show(
                    owner,
                    args.IsChanged
                        ? Tr("RDP Certificate Changed", "Zmiana certyfikatu RDP", "RDP-Zertifikat geändert", "Certificat RDP modifié", "Certificado RDP modificado")
                        : Tr("Verify RDP Certificate", "Weryfikacja certyfikatu RDP", "RDP-Zertifikatsprüfung", "Vérification du certificat RDP", "Verificación del certificado RDP"),
                    args.IsChanged
                        ? Tr("RDP server certificate has changed", "Wykryto zmianę certyfikatu serwera RDP", "Änderung des RDP-Serverzertifikats erkannt", "Modification du certificat du serveur RDP détectée", "Se detectó un cambio en el certificado del servidor RDP")
                        : Tr("Unknown RDP server certificate", "Nieznany certyfikat serwera RDP", "Unbekanntes RDP-Serverzertifikat", "Certificat de serveur RDP inconnu", "Certificado del servidor RDP desconocido"),
                    args.IsChanged
                        ? Tr("The certificate differs from the previously trusted one.", "Certyfikat różni się od wcześniej zaufanego.", "Das Zertifikat unterscheidet sich vom zuvor vertrauten.", "Le certificat diffère de celui précédemment approuvé.", "El certificado difiere del de confianza anterior.")
                        : Tr("The server identity could not be verified by a trusted CA.", "Tożsamość serwera nie została potwierdzona przez zaufany urząd certyfikacji.", "Die Identität des Servers wurde von keiner vertrauenswürdigen CA bestätigt.", "L'identité du serveur n'a pas été vérifiée par une autorité de certification approuvée.", "La identidad del servidor no fue verificada por una CA de confianza."),
                    isWarning: args.IsChanged,
                    fields);
            });
        };
    }

    private void PresentFrame()
    {
        lock (_frameLock)
        {
            if (!_frameDirty || _stagingBuffer is null || _frameWidth <= 0 || _frameHeight <= 0)
                return;

            if (_bitmap is null || _bitmap.PixelWidth != _frameWidth || _bitmap.PixelHeight != _frameHeight)
            {
                _bitmap = new WriteableBitmap(_frameWidth, _frameHeight, 96, 96, PixelFormats.Bgra32, null);
                _image.Source = _bitmap;
            }

            _bitmap.WritePixels(
                new Int32Rect(0, 0, _frameWidth, _frameHeight),
                _stagingBuffer,
                _frameStride,
                0);
            _frameDirty = false;
        }
    }

    private (int X, int Y) MapToRemote(System.Windows.Point pt)
    {
        if (_bitmap is null || _image.ActualWidth <= 0 || _image.ActualHeight <= 0)
            return ((int)pt.X, (int)pt.Y);

        int x = (int)Math.Clamp(pt.X * _bitmap.PixelWidth / _image.ActualWidth, 0, _bitmap.PixelWidth - 1);
        int y = (int)Math.Clamp(pt.Y * _bitmap.PixelHeight / _image.ActualHeight, 0, _bitmap.PixelHeight - 1);
        return (x, y);
    }

    private void WireInputEvents()
    {
        _image.MouseMove += (_, e) =>
        {
            var (x, y) = MapToRemote(e.GetPosition(_image));
            _host.SendMouseMove(x, y);
        };
        _image.MouseDown += (_, e) =>
        {
            _image.Focus();
            var (x, y) = MapToRemote(e.GetPosition(_image));
            int btn = e.ChangedButton switch { MouseButton.Left => 1, MouseButton.Right => 2, MouseButton.Middle => 3, _ => -1 };
            if (btn >= 0) _host.SendMouseButton(btn, true, x, y);
        };
        _image.MouseUp += (_, e) =>
        {
            var (x, y) = MapToRemote(e.GetPosition(_image));
            int btn = e.ChangedButton switch { MouseButton.Left => 1, MouseButton.Right => 2, MouseButton.Middle => 3, _ => -1 };
            if (btn >= 0) _host.SendMouseButton(btn, false, x, y);
        };
        _image.MouseWheel += (_, e) =>
        {
            var (x, y) = MapToRemote(e.GetPosition(_image));
            _host.SendScroll(e.Delta / 120, x, y);
        };
        _image.TextInput += (_, e) =>
        {
            foreach (char c in e.Text)
            {
                if (char.IsControl(c)) continue;
                _host.SendKeyUnicode(c, true);
                _host.SendKeyUnicode(c, false);
            }
            e.Handled = true;
        };
        _image.PreviewKeyDown += (_, e) => HandleKey(e, down: true);
        _image.PreviewKeyUp += (_, e) => HandleKey(e, down: false);
    }

    private void HandleKey(KeyEventArgs e, bool down)
    {
        int special = (e.Key == Key.System ? e.SystemKey : e.Key) switch
        {
            Key.Enter => RdpCoreSpecialKey.Enter,
            Key.Back => RdpCoreSpecialKey.Backspace,
            Key.Tab => RdpCoreSpecialKey.Tab,
            Key.Escape => RdpCoreSpecialKey.Escape,
            Key.Space => RdpCoreSpecialKey.Space,
            Key.Up => RdpCoreSpecialKey.Up,
            Key.Down => RdpCoreSpecialKey.Down,
            Key.Left => RdpCoreSpecialKey.Left,
            Key.Right => RdpCoreSpecialKey.Right,
            Key.Delete => RdpCoreSpecialKey.Delete,
            Key.LeftShift or Key.RightShift => RdpCoreSpecialKey.Shift,
            Key.LeftCtrl or Key.RightCtrl => RdpCoreSpecialKey.Control,
            Key.LeftAlt or Key.RightAlt => RdpCoreSpecialKey.Alt,
            Key.LWin or Key.RWin => RdpCoreSpecialKey.Command,
            _ => 0
        };

        if (special != 0)
        {
            _host.SendKeySpecial(special, down);
            e.Handled = true;
        }
    }

    private void OnViewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_node.AutomaticResize || !_host.IsConnected) return;
        _pendingWidth = Math.Max(640, (int)e.NewSize.Width);
        _pendingHeight = Math.Max(480, (int)e.NewSize.Height);
        _resizeTimer.Stop();
        _resizeTimer.Start();
    }

    public async Task ConnectAsync()
    {
        if (_connectAttempted && _host.IsConnected) return;
        _connectAttempted = true;

        _overlayBanner.Visibility = Visibility.Visible;
        string nodeFolder = _node.RedirectDiskDrivesCustom;
        _host.SharedFolderPath = !string.IsNullOrEmpty(nodeFolder)
            ? nodeFolder
            : (AppSettingsStore.Current.SharedFolderRdp?.Trim() ?? null);

        var opts = new RdpSessionOptions
        {
            Host = _spec.Hostname,
            Port = Port,
            Username = _spec.Username ?? "",
            Password = _spec.Password ?? "",
            Domain = _spec.Domain ?? "",
            Width = Math.Max(1024, (int)(ActualWidth > 100 ? ActualWidth : 1280)),
            Height = Math.Max(768, (int)(ActualHeight > 100 ? ActualHeight : 800)),
            ColorDepth = 32,
            GatewayHost = _spec.Gateway?.Host,
            GatewayPort = _spec.Gateway?.Port ?? 443
        };

        try
        {
            await _host.ConnectAsync(opts);
        }
        catch (Exception ex)
        {
            _overlayDetail.Text = ex.Message;
            _overlayBanner.Visibility = Visibility.Visible;
        }
    }

    public void SendCtrlAltDel() => _ = _host.SendCtrlAltDelAsync();

    public void Disconnect() => _ = _host.DisconnectAsync();

    public void Dispose()
    {
        _resizeTimer.Stop();
        _ = _host.DisposeAsync();
    }
}
