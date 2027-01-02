using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace GhostSocket.Core;

public static class RdpCoreAbiConstants
{
    public const uint AbiVersion = 1;

    public const uint StateDisconnected = 0;
    public const uint StateConnecting = 1;
    public const uint StateConnected = 2;
    public const uint StateReconnecting = 3;
    public const uint StateDisconnecting = 4;
    public const uint StateFailed = 5;

    public const uint ChannelCliprdr = 1u << 0;
    public const uint ChannelDisp = 1u << 1;
    public const uint ChannelRdpGfx = 1u << 2;
    public const uint ChannelRdpDr = 1u << 3;
    public const uint ChannelRdpSnd = 1u << 4;

    public const uint FlagGraphicsPipeline = 1u << 0;
    public const uint FlagViaGateway = 1u << 1;
    public const uint FlagCertTrustedBySystem = 1u << 2;

    public static IReadOnlyList<string> FormatActiveChannels(uint mask)
    {
        var list = new List<string>();
        if ((mask & ChannelCliprdr) != 0) list.Add("cliprdr");
        if ((mask & ChannelDisp) != 0) list.Add("disp");
        if ((mask & ChannelRdpGfx) != 0) list.Add("rdpgfx");
        if ((mask & ChannelRdpDr) != 0) list.Add("rdpdr");
        if ((mask & ChannelRdpSnd) != 0) list.Add("rdpsnd");
        return list;
    }

    public static string FormatState(uint state) => state switch
    {
        StateConnecting => "Connecting",
        StateConnected => "Connected",
        StateReconnecting => "Reconnecting",
        StateDisconnecting => "Disconnecting",
        StateFailed => "Failed",
        _ => "Disconnected"
    };
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct RdpCoreAbiInfo
{
    public uint StructSize;
    public uint AbiVersion;
    public uint StatsV1StructSize;
}

[StructLayout(LayoutKind.Sequential, Pack = 8, CharSet = CharSet.Ansi)]
public unsafe struct RdpCoreStatsV1
{
    public uint StructSize;
    public uint AbiVersion;
    public ulong InBytes;
    public ulong OutBytes;
    public ulong InPackets;
    public ulong OutPackets;
    public uint AverageRtt;
    public uint BaseRtt;
    public uint BandwidthKbps;
    public int Width;
    public int Height;
    public uint ColorDepth;
    public uint ConnectionState;
    public uint ActiveChannelsMask;
    public uint Flags;
    public fixed byte CodecName[64];
    public fixed byte CertSubject[256];
    public fixed byte CertIssuer[256];
    public fixed byte CertFingerprint[128];

    public bool GraphicsPipeline => (Flags & RdpCoreAbiConstants.FlagGraphicsPipeline) != 0;
    public bool ViaGateway => (Flags & RdpCoreAbiConstants.FlagViaGateway) != 0;
    public bool CertTrustedBySystem => (Flags & RdpCoreAbiConstants.FlagCertTrustedBySystem) != 0;

    public string GetCodecName()
    {
        fixed (byte* p = CodecName)
            return Marshal.PtrToStringUTF8((IntPtr)p) ?? "";
    }

    public string GetCertSubject()
    {
        fixed (byte* p = CertSubject)
            return Marshal.PtrToStringUTF8((IntPtr)p) ?? "";
    }

    public string GetCertIssuer()
    {
        fixed (byte* p = CertIssuer)
            return Marshal.PtrToStringUTF8((IntPtr)p) ?? "";
    }

    public string GetCertFingerprint()
    {
        fixed (byte* p = CertFingerprint)
            return Marshal.PtrToStringUTF8((IntPtr)p) ?? "";
    }
}

public sealed record NativeDiagnosticReport(
    bool AllDependenciesPresent,
    bool LibraryLoaded,
    bool AbiCompatible,
    uint? NativeAbiVersion,
    uint? NativeStatsV1Size,
    int ManagedStatsV1Size,
    string SearchDirectory,
    IReadOnlyList<string> MissingFiles,
    IReadOnlyList<string> Errors)
{
    public bool IsHealthy => AllDependenciesPresent && LibraryLoaded && AbiCompatible && Errors.Count == 0;
}

/// <summary>
/// Diagnostic probe for RDPCore.dll and its FreeRDP/WinPR/OpenSSL dependencies.
/// Verifies DLL loadability and C &lt;-&gt; C# ABI compatibility before creating any RDP session.
/// </summary>
public static class NativeLibraryDiagnostics
{
    private static readonly string[] RequiredLibraries =
    [
        "RDPCore.dll",
        "freerdp3.dll",
        "freerdp-client3.dll",
        "winpr3.dll",
        "libcrypto-3-x64.dll",
        "libssl-3-x64.dll"
    ];

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetAbiInfoDelegate(ref RdpCoreAbiInfo info);

    public static NativeDiagnosticReport ProbeRdpCore(string? directory = null)
    {
        string searchDir = directory ?? AppContext.BaseDirectory;
        var missing = new List<string>();
        var errors = new List<string>();

        foreach (var dll in RequiredLibraries)
        {
            if (!File.Exists(Path.Combine(searchDir, dll)))
                missing.Add(dll);
        }

        string rdpCorePath = Path.Combine(searchDir, "RDPCore.dll");
        int managedStatsSize = Marshal.SizeOf<RdpCoreStatsV1>();

        if (!File.Exists(rdpCorePath))
        {
            errors.Add($"RDPCore.dll not found in '{searchDir}'.");
            return new NativeDiagnosticReport(false, false, false, null, null, managedStatsSize, searchDir, missing, errors);
        }

        IntPtr handle = IntPtr.Zero;
        try
        {
            if (!NativeLibrary.TryLoad(rdpCorePath, out handle))
            {
                errors.Add($"NativeLibrary.TryLoad failed for '{rdpCorePath}'. Last Win32 error: {Marshal.GetLastWin32Error()}.");
                return new NativeDiagnosticReport(missing.Count == 0, false, false, null, null, managedStatsSize, searchDir, missing, errors);
            }

            if (!NativeLibrary.TryGetExport(handle, "rdpcore_get_abi_info", out var abiExport))
            {
                errors.Add("Export 'rdpcore_get_abi_info' not found. Rebuild RDPCore.dll with ABI v1.");
                return new NativeDiagnosticReport(missing.Count == 0, true, false, null, null, managedStatsSize, searchDir, missing, errors);
            }

            var getAbi = Marshal.GetDelegateForFunctionPointer<GetAbiInfoDelegate>(abiExport);
            var info = new RdpCoreAbiInfo { StructSize = (uint)Marshal.SizeOf<RdpCoreAbiInfo>() };
            if (getAbi(ref info) != 0)
            {
                errors.Add("rdpcore_get_abi_info returned non-zero error code.");
                return new NativeDiagnosticReport(missing.Count == 0, true, false, null, null, managedStatsSize, searchDir, missing, errors);
            }

            bool abiOk = info.AbiVersion == RdpCoreAbiConstants.AbiVersion &&
                         (info.StatsV1StructSize == 0 || info.StatsV1StructSize == (uint)managedStatsSize);
            if (!abiOk)
            {
                errors.Add(
                    $"ABI mismatch: native version={info.AbiVersion} (expected {RdpCoreAbiConstants.AbiVersion}), " +
                    $"native statsSize={info.StatsV1StructSize} (managed={managedStatsSize}).");
            }

            // Verify rdpcore_create is actually exported (regression guard for missing RDPCORE_API).
            if (!NativeLibrary.TryGetExport(handle, "rdpcore_create", out _))
            {
                abiOk = false;
                errors.Add("Export 'rdpcore_create' missing from RDPCore.dll.");
            }

            return new NativeDiagnosticReport(
                missing.Count == 0,
                true,
                abiOk,
                info.AbiVersion,
                info.StatsV1StructSize,
                managedStatsSize,
                searchDir,
                missing,
                errors);
        }
        catch (Exception ex)
        {
            errors.Add($"Exception probing RDPCore.dll: {ex.Message}");
            return new NativeDiagnosticReport(missing.Count == 0, handle != IntPtr.Zero, false, null, null, managedStatsSize, searchDir, missing, errors);
        }
        finally
        {
            if (handle != IntPtr.Zero)
                NativeLibrary.Free(handle);
        }
    }
}
