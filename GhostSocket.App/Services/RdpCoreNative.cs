using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using GhostSocket.Core;
using Microsoft.Win32.SafeHandles;

namespace GhostSocket.App.Services;

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct RdpCoreAbiInfo
{
    public uint StructSize;
    public uint AbiVersion;
    public uint StatsStructSize;
}

public static class RdpCoreSpecialKey
{
    public const int Enter = 1;
    public const int Backspace = 2;
    public const int Tab = 3;
    public const int Escape = 4;
    public const int Space = 5;
    public const int Up = 6;
    public const int Down = 7;
    public const int Left = 8;
    public const int Right = 9;
    public const int Delete = 10;
    public const int Shift = 11;
    public const int Control = 12;
    public const int Alt = 13;
    public const int Command = 14;
}

[StructLayout(LayoutKind.Sequential)]
public struct RdpCoreCallbacks
{
    public IntPtr onConnected;
    public IntPtr onImage;
    public IntPtr onDisconnected;
    public IntPtr onReconnecting;
    public IntPtr onClipboardRemoteFormats;
    public IntPtr onClipboardRemoteData;
    public IntPtr onClipboardDataRequested;
    public IntPtr onClipboardFilesRequested;
    public IntPtr onClipboardRemoteFiles;
    public IntPtr onClipboardFileContents;
    public IntPtr onClipboardChannelClosed;
    public IntPtr onLegacyGraphicsSuggested;
    public IntPtr onCursorShape;
    public IntPtr onCursorHidden;
    public IntPtr onCursorDefault;
    public IntPtr onGatewayMessage;
    public IntPtr onVerifyCertificate;
}

public sealed class RdpCoreSafeHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private readonly Action<IntPtr>? _release;

    public RdpCoreSafeHandle() : base(ownsHandle: true) { }

    public RdpCoreSafeHandle(IntPtr existingHandle, Action<IntPtr>? release = null)
        : base(ownsHandle: true)
    {
        _release = release;
        SetHandle(existingHandle);
    }

    protected override bool ReleaseHandle()
    {
        if (handle == IntPtr.Zero) return true;
        try
        {
            _release?.Invoke(handle);
        }
        catch { }
        finally
        {
            SetHandleAsInvalid();
        }
        return true;
    }
}

public sealed class RdpCoreNative : IDisposable
{
    public const uint ExpectedAbiVersion = 1u;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void OnConnectedCallback(IntPtr ctx, int width, int height);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void OnImageCallback(IntPtr ctx, IntPtr bgra, int width, int height, int stride);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void OnDisconnectedCallback(IntPtr ctx, IntPtr errorUtf8, IntPtr reasonKeyUtf8);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void OnReconnectingCallback(IntPtr ctx, int attempt);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public delegate bool OnVerifyCertificateCallback(
        IntPtr ctx,
        IntPtr hostUtf8,
        int port,
        IntPtr commonNameUtf8,
        IntPtr subjectUtf8,
        IntPtr issuerUtf8,
        IntPtr fingerprintUtf8,
        [MarshalAs(UnmanagedType.I1)] bool isChanged,
        IntPtr oldFingerprintUtf8);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetAbiInfoDelegate(out RdpCoreAbiInfo info);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void InitCryptoDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string? modulesDir);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetDiagLogDelegate(int enabled, [MarshalAs(UnmanagedType.LPUTF8Str)] string? dir);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr CreateDelegate(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string host,
        int port,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? user,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? domain,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? pass,
        int width,
        int height,
        int scalePercent,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? sharePath,
        int useLegacyGraphics,
        RdpCoreCallbacks cb,
        IntPtr ctx);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetAuthLevelDelegate(IntPtr core, int authLevel);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetGatewayDelegate(
        IntPtr core,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string host,
        int port,
        int usage,
        [MarshalAs(UnmanagedType.I1)] bool sameCredentials,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? user,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? domain,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? pass);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SimpleInstanceDelegate(IntPtr core);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ResizeDelegate(IntPtr core, int width, int height, int scalePercent);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MouseMoveDelegate(IntPtr core, int x, int y);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MouseButtonDelegate(IntPtr core, int button, [MarshalAs(UnmanagedType.I1)] bool down, int x, int y);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ScrollDelegate(IntPtr core, int steps, int x, int y);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KeyUnicodeDelegate(IntPtr core, ushort unicode, [MarshalAs(UnmanagedType.I1)] bool down);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KeySpecialDelegate(IntPtr core, int key, [MarshalAs(UnmanagedType.I1)] bool down);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KeyScancodeDelegate(IntPtr core, byte code, [MarshalAs(UnmanagedType.I1)] bool extended, [MarshalAs(UnmanagedType.I1)] bool down);

    private readonly IntPtr _moduleHandle;
    private readonly GetAbiInfoDelegate _getAbiInfo;
    private readonly InitCryptoDelegate? _initCrypto;
    private readonly SetDiagLogDelegate? _setDiagLog;
    private readonly CreateDelegate _create;
    private readonly SetAuthLevelDelegate? _setAuthLevel;
    private readonly SetGatewayDelegate? _setGateway;
    private readonly SimpleInstanceDelegate _start;
    private readonly SimpleInstanceDelegate _stop;
    private readonly SimpleInstanceDelegate _free;
    private readonly ResizeDelegate? _resize;
    private readonly MouseMoveDelegate? _mouseMove;
    private readonly MouseButtonDelegate? _mouseButton;
    private readonly ScrollDelegate? _scroll;
    private readonly KeyUnicodeDelegate? _keyUnicode;
    private readonly KeySpecialDelegate? _keySpecial;
    private readonly KeyScancodeDelegate? _keyScancode;
    private int _disposed;

    public RdpCoreAbiInfo AbiInfo { get; }
    public string DllPath { get; }

    private RdpCoreNative(
        string dllPath,
        IntPtr moduleHandle,
        RdpCoreAbiInfo abiInfo,
        GetAbiInfoDelegate getAbiInfo,
        InitCryptoDelegate? initCrypto,
        SetDiagLogDelegate? setDiagLog,
        CreateDelegate create,
        SetAuthLevelDelegate? setAuthLevel,
        SetGatewayDelegate? setGateway,
        SimpleInstanceDelegate start,
        SimpleInstanceDelegate stop,
        SimpleInstanceDelegate free,
        ResizeDelegate? resize,
        MouseMoveDelegate? mouseMove,
        MouseButtonDelegate? mouseButton,
        ScrollDelegate? scroll,
        KeyUnicodeDelegate? keyUnicode,
        KeySpecialDelegate? keySpecial,
        KeyScancodeDelegate? keyScancode)
    {
        DllPath = dllPath;
        _moduleHandle = moduleHandle;
        AbiInfo = abiInfo;
        _getAbiInfo = getAbiInfo;
        _initCrypto = initCrypto;
        _setDiagLog = setDiagLog;
        _create = create;
        _setAuthLevel = setAuthLevel;
        _setGateway = setGateway;
        _start = start;
        _stop = stop;
        _free = free;
        _resize = resize;
        _mouseMove = mouseMove;
        _mouseButton = mouseButton;
        _scroll = scroll;
        _keyUnicode = keyUnicode;
        _keySpecial = keySpecial;
        _keyScancode = keyScancode;
    }

    private static T? TryGetDelegate<T>(IntPtr handle, string name) where T : Delegate =>
        NativeLibrary.TryGetExport(handle, name, out var ptr)
            ? Marshal.GetDelegateForFunctionPointer<T>(ptr)
            : null;

    private static T GetRequiredDelegate<T>(IntPtr handle, string name) where T : Delegate =>
        TryGetDelegate<T>(handle, name)
        ?? throw new EntryPointNotFoundException($"RDPCore.dll nie eksportuje wymaganej funkcji '{name}'.");

    public static RdpCoreNative LoadAndVerify(string? baseDirectory = null)
    {
        var dir = baseDirectory ?? AppContext.BaseDirectory;
        var report = GhostSocket.Core.NativeLibraryDiagnostics.ProbeRdpCore(dir);
        if (!report.IsHealthy)
        {
            var details = string.Join("; ", report.Errors.Concat(report.MissingFiles.Select(m => $"brak {m}")));
            throw new DllNotFoundException($"RDPCore.dll nie jest gotowa: {details}");
        }

        var dllPath = Path.Combine(dir, "RDPCore.dll");
        var handle = NativeLibrary.Load(dllPath);
        try
        {
            var getAbi = GetRequiredDelegate<GetAbiInfoDelegate>(handle, "rdpcore_get_abi_info");
            var rc = getAbi(out var info);
            if (rc != 0)
                throw new InvalidOperationException($"rdpcore_get_abi_info zwrócił błąd: {rc}.");

            var initCrypto = TryGetDelegate<InitCryptoDelegate>(handle, "rdpcore_init_crypto");
            initCrypto?.Invoke(null);

            return new RdpCoreNative(
                dllPath,
                handle,
                info,
                getAbi,
                initCrypto,
                TryGetDelegate<SetDiagLogDelegate>(handle, "rdpcore_set_diagnostic_logging"),
                GetRequiredDelegate<CreateDelegate>(handle, "rdpcore_create"),
                TryGetDelegate<SetAuthLevelDelegate>(handle, "rdpcore_set_auth_level"),
                TryGetDelegate<SetGatewayDelegate>(handle, "rdpcore_set_gateway"),
                GetRequiredDelegate<SimpleInstanceDelegate>(handle, "rdpcore_start"),
                GetRequiredDelegate<SimpleInstanceDelegate>(handle, "rdpcore_stop"),
                GetRequiredDelegate<SimpleInstanceDelegate>(handle, "rdpcore_free"),
                TryGetDelegate<ResizeDelegate>(handle, "rdpcore_resize"),
                TryGetDelegate<MouseMoveDelegate>(handle, "rdpcore_mouse_move"),
                TryGetDelegate<MouseButtonDelegate>(handle, "rdpcore_mouse_button"),
                TryGetDelegate<ScrollDelegate>(handle, "rdpcore_scroll"),
                TryGetDelegate<KeyUnicodeDelegate>(handle, "rdpcore_key_unicode"),
                TryGetDelegate<KeySpecialDelegate>(handle, "rdpcore_key_special"),
                TryGetDelegate<KeyScancodeDelegate>(handle, "rdpcore_key_scancode"));
        }
        catch
        {
            NativeLibrary.Free(handle);
            throw;
        }
    }

    public RdpCoreSafeHandle CreateSession(
        string host, int port, string? user, string? domain, string? pass,
        int width, int height, int scalePercent, string? sharePath, int useLegacyGraphics,
        RdpCoreCallbacks callbacks, IntPtr ctx)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        var ptr = _create(host, port, user, domain, pass, width, height, scalePercent, sharePath, useLegacyGraphics, callbacks, ctx);
        if (ptr == IntPtr.Zero)
            throw new InvalidOperationException($"rdpcore_create zwrócił NULL dla {host}:{port}.");
        return new RdpCoreSafeHandle(ptr, p => _free(p));
    }

    public void SetDiagnosticLogging(bool enabled, string? dir) => _setDiagLog?.Invoke(enabled ? 1 : 0, dir);
    public void SetAuthLevel(IntPtr core, int authLevel) => _setAuthLevel?.Invoke(core, authLevel);
    public void SetGateway(IntPtr core, string host, int port, int usage, bool sameCreds, string? user, string? domain, string? pass)
        => _setGateway?.Invoke(core, host, port, usage, sameCreds, user, domain, pass);
    public void Start(IntPtr core) => _start(core);
    public void Stop(IntPtr core) => _stop(core);
    public void Resize(IntPtr core, int width, int height, int scalePercent) => _resize?.Invoke(core, width, height, scalePercent);
    public void MouseMove(IntPtr core, int x, int y) => _mouseMove?.Invoke(core, x, y);
    public void MouseButton(IntPtr core, int button, bool down, int x, int y) => _mouseButton?.Invoke(core, button, down, x, y);
    public void Scroll(IntPtr core, int steps, int x, int y) => _scroll?.Invoke(core, steps, x, y);
    public void KeyUnicode(IntPtr core, ushort unicode, bool down) => _keyUnicode?.Invoke(core, unicode, down);
    public void KeySpecial(IntPtr core, int key, bool down) => _keySpecial?.Invoke(core, key, down);
    public void KeyScancode(IntPtr core, byte code, bool extended, bool down) => _keyScancode?.Invoke(core, code, extended, down);

    public void Dispose()
    {
        if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0) return;
        NativeLibrary.Free(_moduleHandle);
    }
}
