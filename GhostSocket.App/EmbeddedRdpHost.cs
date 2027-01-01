using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using GhostSocket.App.Services;
using GhostSocket.Core;

namespace GhostSocket.App.Controls;

/// <summary>
/// Native RDP host backed by Windows ActiveX mstscax.dll (IMsRdpClient9NotSafeForScripting / MsRdpClient8).
/// </summary>
public sealed class EmbeddedRdpHost : Grid, IDisposable
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool DefineDosDeviceW(uint dwFlags, string lpDeviceName, string? lpTargetPath);

    private const uint DDD_REMOVE_DEFINITION = 0x00000002;

    private sealed class RdpAxControl : AxHost
    {
        // CLSID MsRdpClient9NotSafeForScripting: {301B94BA-5D25-4A12-BFFE-3B6E7A616585}
        public RdpAxControl() : base("301b94ba-5d25-4a12-bffe-3b6e7a616585") { }

        public object? Ocx => GetOcx();
    }

    private readonly WindowsFormsHost _wfHost;
    private readonly RdpAxControl _axControl;
    private readonly Border _overlayBanner;
    private readonly TextBlock _overlayTitle;
    private readonly TextBlock _overlayDetail;
    private readonly RDPSessionSpec _spec;
    private readonly MRNGNode _node;
    private string? _mappedVirtualDrive;
    private bool _connected;
    private bool _connectAttempted;

    public event Action<string>? StatusChanged;
    public event Action<string>? SessionDisconnected;

    public EmbeddedRdpHost(MRNGNode node, RDPSessionSpec spec)
    {
        _node = node;
        _spec = spec;
        Background = ThemeBrushes.Rgb(18, 20, 26);

        _axControl = new RdpAxControl
        {
            Dock = DockStyle.Fill,
            Visible = true
        };

        _wfHost = new WindowsFormsHost
        {
            Child = _axControl,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = System.Windows.VerticalAlignment.Stretch
        };

        _overlayTitle = new TextBlock
        {
            Text = $"Connecting to {_spec.Hostname}:{(_spec.Port > 0 ? _spec.Port : 3389)}...",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrushes.Rgb(248, 250, 252),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };

        _overlayDetail = new TextBlock
        {
            Text = "Initializing Windows Remote Desktop ActiveX client...",
            FontSize = 12,
            Foreground = ThemeBrushes.Rgb(148, 163, 184),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 6, 0, 14)
        };

        var reconnectBtn = new System.Windows.Controls.Button
        {
            Content = "Reconnect RDP",
            Padding = new Thickness(14, 6, 14, 6),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        reconnectBtn.Click += (_, _) =>
        {
            _connectAttempted = false;
            _connected = false;
            Connect();
        };

        var bannerStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            MaxWidth = 520
        };
        bannerStack.Children.Add(_overlayTitle);
        bannerStack.Children.Add(_overlayDetail);
        bannerStack.Children.Add(reconnectBtn);

        _overlayBanner = new Border
        {
            Background = ThemeBrushes.Argb(235, 18, 20, 26),
            Padding = new Thickness(24),
            Child = bannerStack,
            Visibility = Visibility.Visible
        };

        Children.Add(_wfHost);
        Children.Add(_overlayBanner);

        Loaded += OnLoaded;
        SizeChanged += OnHostSizeChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_connectAttempted) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(Connect));
    }

    private string? MapSharedFolderToVirtualDrive(string folderPath)
    {
        UnmapVirtualDrive();
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return null;

        string fullTarget = Path.GetFullPath(folderPath).TrimEnd('\\');
        var usedDrives = DriveInfo.GetDrives();
        for (char letter = 'Z'; letter >= 'M'; letter--)
        {
            string driveName = $"{letter}:";
            bool inUse = false;
            foreach (var d in usedDrives)
            {
                if (d.Name.StartsWith(driveName, StringComparison.OrdinalIgnoreCase))
                {
                    inUse = true;
                    break;
                }
            }
            if (!inUse && DefineDosDeviceW(0, driveName, fullTarget))
            {
                _mappedVirtualDrive = driveName;
                return driveName;
            }
        }
        return null;
    }

    private void UnmapVirtualDrive()
    {
        if (string.IsNullOrEmpty(_mappedVirtualDrive)) return;
        try
        {
            DefineDosDeviceW(DDD_REMOVE_DEFINITION, _mappedVirtualDrive, null);
        }
        catch { }
        finally
        {
            _mappedVirtualDrive = null;
        }
    }

    public void Connect()
    {
        if (_connectAttempted && _connected) return;
        _connectAttempted = true;

        try
        {
            _overlayBanner.Visibility = Visibility.Visible;
            _overlayTitle.Text = $"Connecting to {_spec.Hostname}:{(_spec.Port > 0 ? _spec.Port : 3389)}...";
            _overlayDetail.Text = "Starting Remote Desktop session...";

            string nodeFolder = _node.RedirectDiskDrivesCustom; string sharedFolder = !string.IsNullOrEmpty(nodeFolder) ? nodeFolder : (AppSettingsStore.Current.SharedFolderRdp?.Trim() ?? string.Empty);
            string? virtualDrive = MapSharedFolderToVirtualDrive(sharedFolder);
            bool hasSharedFolder = !string.IsNullOrEmpty(virtualDrive) || (!string.IsNullOrEmpty(sharedFolder) && Directory.Exists(sharedFolder));

            ((ISupportInitialize)_axControl).BeginInit();
            _axControl.CreateControl();
            ((ISupportInitialize)_axControl).EndInit();

            var _ = _axControl.Handle;

            object? ocx = _axControl.Ocx;
            if (ocx is null)
            {
                ShowError("ActiveX mstscax.dll initialization failed (OCX object is null).");
                return;
            }

            Type t = ocx.GetType();
            int port = _spec.Port > 0 ? _spec.Port : 3389;
            SetProp(ocx, t, "Server", _spec.Hostname);
            SetProp(ocx, t, "UserName", _spec.Username);
            if (!string.IsNullOrEmpty(_spec.Domain))
                SetProp(ocx, t, "Domain", _spec.Domain);

            int w = Math.Max(1024, (int)(ActualWidth > 100 ? ActualWidth : 1280));
            int h = Math.Max(768, (int)(ActualHeight > 100 ? ActualHeight : 800));
            SetProp(ocx, t, "DesktopWidth", w);
            SetProp(ocx, t, "DesktopHeight", h);
            SetProp(ocx, t, "ColorDepth", 32);
            SetProp(ocx, t, "FullScreen", false);

            bool redirectDrives = _node.RedirectDiskDrives || hasSharedFolder;

            object? adv = GetProp(ocx, t, "AdvancedSettings9")
                       ?? GetProp(ocx, t, "AdvancedSettings8")
                       ?? GetProp(ocx, t, "AdvancedSettings7");
            if (adv is not null)
            {
                Type advT = adv.GetType();
                SetProp(adv, advT, "RDPPort", port);
                SetProp(adv, advT, "EnableCredSspSupport", true);
                SetProp(adv, advT, "NegotiateSecurityLayer", true);
                SetProp(adv, advT, "AuthenticationLevel", (uint)_spec.AuthenticationLevelCode);
                SetProp(adv, advT, "SmartSizing", true);
                SetProp(adv, advT, "DisplayConnectionBar", true);
                SetProp(adv, advT, "PinConnectionBar", false);
                SetProp(adv, advT, "RedirectDrives", redirectDrives);
                SetProp(adv, advT, "RedirectDynamicDrives", redirectDrives);
                SetProp(adv, advT, "RedirectDevices", redirectDrives);
                SetProp(adv, advT, "RedirectPrinters", _node.Resolved("RedirectPrinters", "InheritRedirectPrinters") == "true");
                SetProp(adv, advT, "RedirectClipboard", true);
                SetProp(adv, advT, "ContainerHandledFullScreen", 0);

                if (!string.IsNullOrEmpty(_spec.Password))
                    SetProp(adv, advT, "ClearTextPassword", _spec.Password);
            }

            if (_spec.Gateway is { } gw)
            {
                object? ts = GetProp(ocx, t, "TransportSettings2") ?? GetProp(ocx, t, "TransportSettings");
                if (ts is not null)
                {
                    Type tsT = ts.GetType();
                    SetProp(ts, tsT, "GatewayUsageMethod", (uint)gw.UsageMode);
                    SetProp(ts, tsT, "GatewayHostname", gw.Port == 443 ? gw.Host : $"{gw.Host}:{gw.Port}");
                    SetProp(ts, tsT, "GatewayProfileUsageMethod", 1u);
                    SetProp(ts, tsT, "GatewayCredsSource", 0u);
                    SetProp(ts, tsT, "GatewayUsername", gw.Username);
                    SetProp(ts, tsT, "GatewayDomain", gw.Domain);
                    if (!string.IsNullOrEmpty(gw.Password))
                        SetProp(ts, tsT, "GatewayPassword", gw.Password);
                }
            }

            // Ensure the ActiveX host has a dark background before first frame arrives.
            try { _axControl.BackColor = System.Drawing.Color.FromArgb(18, 20, 26); } catch { }
            if (ActualWidth > 100 && ActualHeight > 100)
            {
                SetProp(ocx, t, "DesktopWidth", (int)ActualWidth);
                SetProp(ocx, t, "DesktopHeight", (int)ActualHeight);
            }
            t.InvokeMember("Connect", BindingFlags.InvokeMethod, null, ocx, null);
            _connected = true;
            _overlayBanner.Visibility = Visibility.Collapsed;
            _axControl.Refresh();
            _axControl.Update();
            _axControl.Focus();

            string driveNote = virtualDrive is not null ? $" (shared folder -> \\\\tsclient\\{virtualDrive[0]})" : "";
            StatusChanged?.Invoke($"Connected to {_spec.Hostname}:{port}{driveNote}");
        }
        catch (Exception ex)
        {
            UnmapVirtualDrive();
            string msg = ex.InnerException?.Message ?? ex.Message;
            ShowError(msg);
        }
    }

    private void ShowError(string message)
    {
        _connected = false;
        _overlayTitle.Text = $"RDP Connection Failed ({_spec.Hostname})";
        _overlayDetail.Text = message;
        _overlayBanner.Visibility = Visibility.Visible;
        SessionDisconnected?.Invoke(message);
    }

    public void SendCtrlAltDel()
    {
        try
        {
            _axControl.Focus();
            SendKeys.SendWait("^%{END}");
        }
        catch { }
    }

    private void OnHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_connected || !_node.AutomaticResize) return;
        try
        {
            object? ocx = _axControl.Ocx;
            if (ocx is null) return;
            uint w = (uint)Math.Max(640, (int)e.NewSize.Width);
            uint h = (uint)Math.Max(480, (int)e.NewSize.Height);
            ocx.GetType().InvokeMember(
                "UpdateSessionDisplaySettings",
                BindingFlags.InvokeMethod,
                null,
                ocx,
                new object[] { w, h, w, h, 0u, 100u, 100u });
        }
        catch { /* Supported on Windows 8.1+ / Server 2012 R2+ */ }
    }

    public void Disconnect()
    {
        if (_connected)
        {
            try
            {
                object? ocx = _axControl.Ocx;
                ocx?.GetType().InvokeMember("Disconnect", BindingFlags.InvokeMethod, null, ocx, null);
            }
            catch { }
            finally
            {
                _connected = false;
            }
        }
        UnmapVirtualDrive();
    }

    public void Dispose()
    {
        Disconnect();
        _wfHost.Dispose();
    }

    private static void SetProp(object target, Type type, string name, object value)
    {
        try
        {
            type.InvokeMember(name, BindingFlags.SetProperty, null, target, new[] { value });
        }
        catch { }
    }

    private static object? GetProp(object target, Type type, string name)
    {
        try
        {
            return type.InvokeMember(name, BindingFlags.GetProperty, null, target, null);
        }
        catch
        {
            return null;
        }
    }
}


