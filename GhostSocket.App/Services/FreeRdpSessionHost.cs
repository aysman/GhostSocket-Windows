using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using GhostSocket.Core;

namespace GhostSocket.App.Services;

public sealed record RdpFrameEventArgs(IntPtr BgraPointer, int Width, int Height, int Stride);

public sealed class RdpCertificatePromptArgs : EventArgs
{
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required string CommonName { get; init; }
    public required string Subject { get; init; }
    public required string Issuer { get; init; }
    public required string Fingerprint { get; init; }
    public required bool IsChanged { get; init; }
    public string OldFingerprint { get; init; } = "";
}

public sealed class FreeRdpSessionHost : IRdpSessionHost
{
    [DllImport("ws2_32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern int WSAStartup(ushort wVersionRequested, out WSAData lpWSAData);

    [StructLayout(LayoutKind.Sequential)]
    private struct WSAData
    {
        public ushort wVersion;
        public ushort wHighVersion;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 512)]
        public byte[] Padding;
    }

    private static bool _wsaInitialized;

    private static void EnsureWinsockInitialized()
    {
        if (_wsaInitialized) return;
        _ = WSAStartup(0x0202, out _);
        _wsaInitialized = true;
    }
    private RdpCoreNative? _native;
    private RdpCoreSafeHandle? _instance;
    private RdpSessionState _state = RdpSessionState.Disconnected;
    private int _disposed;

    // Utrzymujemy referencje do delegatów, aby GC nie zwolnił ich podczas działania wątku FreeRDP
    private RdpCoreNative.OnConnectedCallback? _cbConnected;
    private RdpCoreNative.OnImageCallback? _cbImage;
    private RdpCoreNative.OnDisconnectedCallback? _cbDisconnected;
    private RdpCoreNative.OnReconnectingCallback? _cbReconnecting;
    private RdpCoreNative.OnVerifyCertificateCallback? _cbVerifyCert;

    public RdpBackendKind Backend => RdpBackendKind.FreeRdp3;
    public RdpSessionState State => _state;
    public bool IsConnected => _state == RdpSessionState.Connected;

    public event EventHandler<RdpSessionState>? StateChanged;
    public event EventHandler<string>? StatusMessage;
    public event EventHandler<Exception>? ErrorOccurred;

    /// <summary>Wywoływane synchronicznie na wątku FreeRDP — bufor BgraPointer należy skopiować natychmiast.</summary>
    public event Action<RdpFrameEventArgs>? FrameReceived;

    /// <summary>Opcjonalny hook UI do pytania użytkownika o nieznany/zmieniony certyfikat.</summary>
    public Func<RdpCertificatePromptArgs, CertificateDecision>? CertificatePromptHandler { get; set; }

    public int AuthLevel { get; set; } = 0; // 0 = TOFU, 1 = Warn, 2 = Strict CA
    public string? SharedFolderPath { get; set; }
    public bool UseLegacyGraphics { get; set; }

    public Task ConnectAsync(RdpSessionOptions options, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        ArgumentNullException.ThrowIfNull(options);

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            SetState(RdpSessionState.Connecting);

            try
            {
                EnsureWinsockInitialized();
                _native ??= RdpCoreNative.LoadAndVerify();
                _native.SetDiagnosticLogging(true, @"D:\Projekty\tymczasowe");
                StatusMessage?.Invoke(this, $"Łączenie (FreeRDP 3) z {options.Host}:{options.Port}...");

                _instance?.Dispose();
                _instance = null;

                _cbConnected = OnNativeConnected;
                _cbImage = OnNativeImage;
                _cbDisconnected = OnNativeDisconnected;
                _cbReconnecting = OnNativeReconnecting;
                _cbVerifyCert = OnNativeVerifyCertificate;

                var callbacks = new RdpCoreCallbacks
                {
                    onConnected = Marshal.GetFunctionPointerForDelegate(_cbConnected),
                    onImage = Marshal.GetFunctionPointerForDelegate(_cbImage),
                    onDisconnected = Marshal.GetFunctionPointerForDelegate(_cbDisconnected),
                    onReconnecting = Marshal.GetFunctionPointerForDelegate(_cbReconnecting),
                    onVerifyCertificate = Marshal.GetFunctionPointerForDelegate(_cbVerifyCert)
                };

                _instance = _native.CreateSession(
                    options.Host,
                    options.Port,
                    string.IsNullOrEmpty(options.Username) ? null : options.Username,
                    string.IsNullOrEmpty(options.Domain) ? null : options.Domain,
                    string.IsNullOrEmpty(options.Password) ? null : options.Password,
                    Math.Max(640, options.Width),
                    Math.Max(480, options.Height),
                    100,
                    null, /* tymczasowo wyłączony rdpdr dla testu przekierowania RDSTLS */
                    UseLegacyGraphics ? 1 : 0,
                    callbacks,
                    IntPtr.Zero);

                IntPtr raw = _instance.DangerousGetHandle();
                _native.SetAuthLevel(raw, AuthLevel);

                if (!string.IsNullOrWhiteSpace(options.GatewayHost))
                {
                    _native.SetGateway(
                        raw,
                        options.GatewayHost,
                        options.GatewayPort > 0 ? options.GatewayPort : 443,
                        usage: 2,
                        sameCreds: true,
                        user: string.IsNullOrEmpty(options.Username) ? null : options.Username,
                        domain: string.IsNullOrEmpty(options.Domain) ? null : options.Domain,
                        pass: string.IsNullOrEmpty(options.Password) ? null : options.Password);
                }

                ct.ThrowIfCancellationRequested();
                _native.Start(raw);
            }
            catch (Exception ex)
            {
                SetState(RdpSessionState.Faulted);
                ErrorOccurred?.Invoke(this, ex);
                throw;
            }
        }, ct);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        var instance = Interlocked.Exchange(ref _instance, null);
        if (_state == RdpSessionState.Disconnecting || instance is null)
            return;

        SetState(RdpSessionState.Disconnecting);
        try
        {
            var native = _native;
            await Task.Run(() =>
            {
                if (native is not null && !instance.IsInvalid)
                {
                    native.Stop(instance.DangerousGetHandle());
                }
                instance.Dispose();
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            SetState(RdpSessionState.Disconnected);
            StatusMessage?.Invoke(this, "Sesja FreeRDP 3 rozłączona.");
        }
    }

    public Task ResizeAsync(int width, int height, CancellationToken ct = default)
    {
        if (!IsConnected || _native is null || _instance is null || _instance.IsInvalid)
            return Task.CompletedTask;

        _native.Resize(_instance.DangerousGetHandle(), Math.Max(640, width), Math.Max(480, height), 100);
        return Task.CompletedTask;
    }

    public Task SendCtrlAltDelAsync(CancellationToken ct = default)
    {
        if (!IsConnected || _native is null || _instance is null || _instance.IsInvalid)
            return Task.CompletedTask;

        IntPtr raw = _instance.DangerousGetHandle();
        _native.KeyScancode(raw, 0x1D, false, true);  // Ctrl down
        _native.KeyScancode(raw, 0x38, false, true);  // Alt down
        _native.KeyScancode(raw, 0x53, true, true);   // Delete down (extended)
        _native.KeyScancode(raw, 0x53, true, false);  // Delete up
        _native.KeyScancode(raw, 0x38, false, false); // Alt up
        _native.KeyScancode(raw, 0x1D, false, false); // Ctrl up
        return Task.CompletedTask;
    }

    public void SendMouseMove(int x, int y)
    {
        if (IsConnected && _native is not null && _instance is not null && !_instance.IsInvalid)
            _native.MouseMove(_instance.DangerousGetHandle(), x, y);
    }

    public void SendMouseButton(int button, bool down, int x, int y)
    {
        if (IsConnected && _native is not null && _instance is not null && !_instance.IsInvalid)
            _native.MouseButton(_instance.DangerousGetHandle(), button, down, x, y);
    }

    public void SendScroll(int steps, int x, int y)
    {
        if (IsConnected && _native is not null && _instance is not null && !_instance.IsInvalid)
            _native.Scroll(_instance.DangerousGetHandle(), steps, x, y);
    }

    public void SendKeyUnicode(ushort unicode, bool down)
    {
        if (IsConnected && _native is not null && _instance is not null && !_instance.IsInvalid)
            _native.KeyUnicode(_instance.DangerousGetHandle(), unicode, down);
    }

    public void SendKeySpecial(int key, bool down)
    {
        if (IsConnected && _native is not null && _instance is not null && !_instance.IsInvalid)
            _native.KeySpecial(_instance.DangerousGetHandle(), key, down);
    }

    public void SendKeyScancode(byte code, bool extended, bool down)
    {
        if (IsConnected && _native is not null && _instance is not null && !_instance.IsInvalid)
            _native.KeyScancode(_instance.DangerousGetHandle(), code, extended, down);
    }

    private void OnNativeConnected(IntPtr ctx, int width, int height)
    {
        SetState(RdpSessionState.Connected);
        StatusMessage?.Invoke(this, $"Połączono (FreeRDP 3, {width}x{height})");
    }

    private void OnNativeImage(IntPtr ctx, IntPtr bgra, int width, int height, int stride)
    {
        FrameReceived?.Invoke(new RdpFrameEventArgs(bgra, width, height, stride));
    }

    private void OnNativeReconnecting(IntPtr ctx, int attempt)
    {
        SetState(RdpSessionState.Reconnecting);
        StatusMessage?.Invoke(this, $"Ponawianie połączenia FreeRDP 3 (próba {attempt})...");
    }

    private void OnNativeDisconnected(IntPtr ctx, IntPtr errorUtf8, IntPtr reasonKeyUtf8)
    {
        string? error = errorUtf8 != IntPtr.Zero ? Marshal.PtrToStringUTF8(errorUtf8) : null;
        string? reasonKey = reasonKeyUtf8 != IntPtr.Zero ? Marshal.PtrToStringUTF8(reasonKeyUtf8) : null;

        if (!string.IsNullOrEmpty(error) || !string.IsNullOrEmpty(reasonKey))
        {
            string msg = string.IsNullOrEmpty(error) ? reasonKey! : error;
            SetState(RdpSessionState.Faulted);
            StatusMessage?.Invoke(this, $"Rozłączono FreeRDP 3: {msg}");
            ErrorOccurred?.Invoke(this, new InvalidOperationException(msg));
        }
        else
        {
            SetState(RdpSessionState.Disconnected);
            StatusMessage?.Invoke(this, "Sesja FreeRDP 3 zakończona.");
        }
    }

    private bool OnNativeVerifyCertificate(
        IntPtr ctx,
        IntPtr hostUtf8,
        int port,
        IntPtr commonNameUtf8,
        IntPtr subjectUtf8,
        IntPtr issuerUtf8,
        IntPtr fingerprintUtf8,
        bool isChanged,
        IntPtr oldFingerprintUtf8)
    {
        string host = Marshal.PtrToStringUTF8(hostUtf8) ?? "";
        string cn = Marshal.PtrToStringUTF8(commonNameUtf8) ?? host;
        string subject = Marshal.PtrToStringUTF8(subjectUtf8) ?? "";
        string issuer = Marshal.PtrToStringUTF8(issuerUtf8) ?? "";
        string fp = Marshal.PtrToStringUTF8(fingerprintUtf8) ?? "";
        string oldFp = oldFingerprintUtf8 != IntPtr.Zero ? Marshal.PtrToStringUTF8(oldFingerprintUtf8) ?? "" : "";

        if (CertificatePromptHandler is null)
            return true;

        var decision = CertificatePromptHandler(new RdpCertificatePromptArgs
        {
            Host = host,
            Port = port,
            CommonName = cn,
            Subject = subject,
            Issuer = issuer,
            Fingerprint = fp,
            IsChanged = isChanged,
            OldFingerprint = oldFp
        });

        if (decision == CertificateDecision.TrustAlways)
        {
            if (isChanged)
                RdpCertificateStore.Shared.ReplaceTrusted(host, port, fp, cn, subject, issuer);
            else
                RdpCertificateStore.Shared.TrustNew(host, port, fp, cn, subject, issuer);
        }

        return decision != CertificateDecision.Reject;
    }

    private void SetState(RdpSessionState next)
    {
        if (_state == next) return;
        _state = next;
        StateChanged?.Invoke(this, next);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await DisconnectAsync().ConfigureAwait(false);
        _native?.Dispose();
        _native = null;
    }
}
