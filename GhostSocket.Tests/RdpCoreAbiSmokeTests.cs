using System;
using System.IO;
using System.Runtime.InteropServices;
using Xunit;

namespace GhostSocket.Tests;

public class RdpCoreAbiSmokeTests
{
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct RdpCoreAbiInfo
    {
        public uint StructSize;
        public uint AbiVersion;
        public uint StatsStructSize;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetAbiInfoDelegate(out RdpCoreAbiInfo info);

    [Fact]
    public void RdpCoreDll_LoadsAndExportsAbiInfo()
    {
        var appBin = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "GhostSocket.App", "bin", "Debug", "net9.0-windows"));

        var dllPath = Path.Combine(appBin, "RDPCore.dll");
        Assert.True(File.Exists(dllPath), $"Nie znaleziono RDPCore.dll w {appBin}");

        var handle = NativeLibrary.Load(dllPath);
        try
        {
            Assert.True(
                NativeLibrary.TryGetExport(handle, "rdpcore_create", out _),
                "RDPCore.dll nie eksportuje funkcji rdpcore_create (brak RDPCORE_API?).");

            var hasAbiInfo = NativeLibrary.TryGetExport(handle, "rdpcore_get_abi_info", out var abiPtr);
            Assert.True(hasAbiInfo, "RDPCore.dll nie eksportuje rdpcore_get_abi_info (przekompiluj RDPCore.dll).");

            var getAbiInfo = Marshal.GetDelegateForFunctionPointer<GetAbiInfoDelegate>(abiPtr);
            var rc = getAbiInfo(out var info);

            Assert.Equal(0, rc);
            Assert.Equal((uint)Marshal.SizeOf<RdpCoreAbiInfo>(), info.StructSize);
            Assert.Equal(1u, info.AbiVersion);
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }
}