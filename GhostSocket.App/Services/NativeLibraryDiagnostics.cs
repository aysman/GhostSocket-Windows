using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace GhostSocket.App.Services;

public sealed record NativeDllStatus(string FileName, bool Found, bool Loaded, string? Error);

public static class NativeLibraryDiagnostics
{
    public static readonly string[] RequiredRdpLibraries =
    [
        "RDPCore.dll",
        "freerdp3.dll",
        "winpr3.dll",
        "libcrypto-3-x64.dll",
        "libssl-3-x64.dll",
        "legacy.dll"
    ];

    public static IReadOnlyList<NativeDllStatus> CheckRdpLibraries(string? baseDirectory = null)
    {
        var dir = baseDirectory ?? AppContext.BaseDirectory;
        var results = new List<NativeDllStatus>(RequiredRdpLibraries.Length);

        foreach (var dll in RequiredRdpLibraries)
        {
            var fullPath = Path.Combine(dir, dll);
            if (!File.Exists(fullPath))
            {
                results.Add(new NativeDllStatus(dll, false, false, $"Brak pliku w {dir}"));
                continue;
            }

            if (NativeLibrary.TryLoad(fullPath, out var handle))
            {
                NativeLibrary.Free(handle);
                results.Add(new NativeDllStatus(dll, true, true, null));
            }
            else
            {
                var win32Err = Marshal.GetLastWin32Error();
                results.Add(new NativeDllStatus(dll, true, false, $"TryLoad nie powiódł się (Win32={win32Err})"));
            }
        }

        return results;
    }
}