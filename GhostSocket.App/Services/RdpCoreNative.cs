using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GhostSocket.App.Services;

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct RdpCoreAbiInfo
{
    public uint StructSize;
    public uint AbiVersion;
    public uint StatsStructSize;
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
        catch
        {
            // Zapobiegaj propagacji wyjątków z finalizera
        }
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
    private delegate int GetAbiInfoDelegate(out RdpCoreAbiInfo info);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyDelegate(IntPtr instance);

    private readonly IntPtr _moduleHandle;
    private readonly GetAbiInfoDelegate _getAbiInfo;
    private readonly DestroyDelegate? _destroy;
    private int _disposed;

    public RdpCoreAbiInfo AbiInfo { get; }
    public string DllPath { get; }

    private RdpCoreNative(string dllPath, IntPtr moduleHandle, GetAbiInfoDelegate getAbiInfo, DestroyDelegate? destroy, RdpCoreAbiInfo abiInfo)
    {
        DllPath = dllPath;
        _moduleHandle = moduleHandle;
        _getAbiInfo = getAbiInfo;
        _destroy = destroy;
        AbiInfo = abiInfo;
    }

    public static RdpCoreNative LoadAndVerify(string? baseDirectory = null)
    {
        var dir = baseDirectory ?? AppContext.BaseDirectory;
        var statuses = NativeLibraryDiagnostics.CheckRdpLibraries(dir);
        var missing = statuses.Where(s => !s.Loaded).ToList();
        if (missing.Count > 0)
        {
            var details = string.Join("; ", missing.Select(m => $"{m.FileName}: {m.Error}"));
            throw new DllNotFoundException($"Nie udało się załadować wymaganych bibliotek FreeRDP/RDPCore: {details}");
        }

        var dllPath = Path.Combine(dir, "RDPCore.dll");
        var handle = NativeLibrary.Load(dllPath);
        try
        {
            if (!NativeLibrary.TryGetExport(handle, "rdpcore_create", out _))
                throw new EntryPointNotFoundException("RDPCore.dll nie eksportuje funkcji rdpcore_create.");

            if (!NativeLibrary.TryGetExport(handle, "rdpcore_get_abi_info", out var abiPtr))
                throw new EntryPointNotFoundException("RDPCore.dll nie eksportuje funkcji rdpcore_get_abi_info.");

            var getAbiInfo = Marshal.GetDelegateForFunctionPointer<GetAbiInfoDelegate>(abiPtr);
            var rc = getAbiInfo(out var info);
            if (rc != 0)
                throw new InvalidOperationException($"rdpcore_get_abi_info zwrócił błąd: {rc}.");

            var expectedSize = (uint)Marshal.SizeOf<RdpCoreAbiInfo>();
            if (info.StructSize != expectedSize)
                throw new InvalidOperationException($"Niezgodność rozmiaru RdpCoreAbiInfo: C={info.StructSize}, C#={expectedSize}.");

            if (info.AbiVersion != ExpectedAbiVersion)
                throw new InvalidOperationException($"Niezgodna wersja ABI RDPCore: C={info.AbiVersion}, oczekiwana={ExpectedAbiVersion}.");

            DestroyDelegate? destroy = null;
            if (NativeLibrary.TryGetExport(handle, "rdpcore_destroy", out var destroyPtr))
            {
                destroy = Marshal.GetDelegateForFunctionPointer<DestroyDelegate>(destroyPtr);
            }

            return new RdpCoreNative(dllPath, handle, getAbiInfo, destroy, info);
        }
        catch
        {
            NativeLibrary.Free(handle);
            throw;
        }
    }

    public RdpCoreSafeHandle WrapInstance(IntPtr rawInstance) =>
        new(rawInstance, _destroy is null ? null : ptr => _destroy(ptr));

    public RdpCoreAbiInfo QueryAbiInfo()
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        var rc = _getAbiInfo(out var info);
        if (rc != 0)
            throw new InvalidOperationException($"rdpcore_get_abi_info zwrócił błąd: {rc}.");
        return info;
    }

    public void Dispose()
    {
        if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0) return;
        NativeLibrary.Free(_moduleHandle);
    }
}