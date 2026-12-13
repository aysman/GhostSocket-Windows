using System;
using System.Reflection;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using GhostSocket.Core;

namespace GhostSocket.App.Controls;

/// <summary>
/// Native RDP host backed by Windows ActiveX mstscax.dll (IMsRdpClient9NotSafeForScripting).
/// </summary>
public sealed class EmbeddedRdpHost : WindowsFormsHost
{
    private sealed class RdpAxControl : AxHost
    {
        // CLSID MsRdpClient9NotSafeForScripting: {301B94BA-5D25-4A12-BFFE-3B6E7A616585}
        public RdpAxControl() : base("301b94ba-5d25-4a12-bffe-3b6e7a616585") { }

        public object? Ocx => GetOcx();
    }

    private readonly RdpAxControl _axControl;
    private readonly RDPSessionSpec _spec;
    private readonly MRNGNode _node;
    private bool _connected;

    public event Action<string>? StatusChanged;
    public event Action<string>? SessionDisconnected;

    public EmbeddedRdpHost(MRNGNode node, RDPSessionSpec spec)
    {
        _node = node;
        _spec = spec;
        _axControl = new RdpAxControl
        {
            Dock = DockStyle.Fill
        };
        Child = _axControl;

        Loaded += OnLoaded;
        SizeChanged += OnHostSizeChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_connected) return;
        Connect();
    }

    public void Connect()
    {
        try
        {
            _axControl.CreateControl();
            object? ocx = _axControl.Ocx;
            if (ocx is null)
            {
                SessionDisconnected?.Invoke("Failed to initialize ActiveX mstscax.dll control.");
                return;
            }

            Type t = ocx.GetType();
            SetProp(ocx, t, "Server", _spec.Hostname);
            SetProp(ocx, t, "UserName", _spec.Username);
            if (!string.IsNullOrEmpty(_spec.Domain))
                SetProp(ocx, t, "Domain", _spec.Domain);

            int w = Math.Max(800, (int)ActualWidth);
            int h = Math.Max(600, (int)ActualHeight);
            SetProp(ocx, t, "DesktopWidth", w);
            SetProp(ocx, t, "DesktopHeight", h);
            SetProp(ocx, t, "ColorDepth", 32);

            object? adv = GetProp(ocx, t, "AdvancedSettings9") ?? GetProp(ocx, t, "AdvancedSettings8");
            if (adv is not null)
            {
                Type advT = adv.GetType();
                SetProp(adv, advT, "RDPPort", _spec.Port > 0 ? _spec.Port : 3389);
                SetProp(adv, advT, "EnableCredSspSupport", true);
                SetProp(adv, advT, "AuthenticationLevel", (uint)_spec.AuthenticationLevelCode);
                SetProp(adv, advT, "SmartSizing", true);
                SetProp(adv, advT, "RedirectDrives", _node.RedirectDiskDrives);
                SetProp(adv, advT, "RedirectPrinters", _node.Resolved("RedirectPrinters", "InheritRedirectPrinters") == "true");
                SetProp(adv, advT, "RedirectClipboard", true);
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

            t.InvokeMember("Connect", BindingFlags.InvokeMethod, null, ocx, null);
            _connected = true;
            StatusChanged?.Invoke($"Connected to {_spec.Hostname}:{_spec.Port}");
        }
        catch (Exception ex)
        {
            string msg = ex.InnerException?.Message ?? ex.Message;
            SessionDisconnected?.Invoke($"RDP connection error: {msg}");
        }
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
        catch { /* Supported from Windows 8.1 / IMsRdpClient9 */ }
    }

    public void Disconnect()
    {
        if (!_connected) return;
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

    protected override void Dispose(bool disposing)
    {
        if (disposing) Disconnect();
        base.Dispose(disposing);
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
