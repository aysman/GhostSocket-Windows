using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GhostSocket.Core;

namespace GhostSocket.App.Services;

/// <summary>
/// Opcjonalny backend SSH oparty o systemowy C:\Windows\System32\OpenSSH\ssh.exe.
/// Używa izolowanego pliku known_hosts w %APPDATA%\GhostSocket\known_hosts.
/// </summary>
public sealed class OpenSshTerminalTransport : ITerminalTransport
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _username;
    private readonly string? _privateKeyPath;
    private readonly IReadOnlyList<ConnectionHop> _jumpHops;
    private readonly string _knownHostsPath;
    private readonly bool _isSftpMode;

    private Process? _process;
    private CancellationTokenSource? _readCts;
    private int _disposed;

    public event Action<string>? DataReceived;
    public event Action<string>? Disconnected;

    public bool IsConnected => _process is { HasExited: false };

    public OpenSshTerminalTransport(
        string host,
        int port = 22,
        string username = "",
        string? privateKeyPath = null,
        IReadOnlyList<ConnectionHop>? jumpHops = null,
        bool isSftpMode = false,
        string? knownHostsPath = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _port = port > 0 ? port : 22;
        _username = username ?? "";
        _privateKeyPath = privateKeyPath;
        _jumpHops = jumpHops ?? [];
        _isSftpMode = isSftpMode;

        if (!string.IsNullOrWhiteSpace(knownHostsPath))
        {
            _knownHostsPath = knownHostsPath;
        }
        else
        {
            var appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "GhostSocket");
            Directory.CreateDirectory(appData);
            _knownHostsPath = Path.Combine(appData, "known_hosts");
        }
    }

    public Task ConnectAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        ct.ThrowIfCancellationRequested();

        var exeName = _isSftpMode ? "sftp.exe" : "ssh.exe";
        var systemExe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "OpenSSH",
            exeName);

        var fileName = File.Exists(systemExe) ? systemExe : exeName;

        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (!_isSftpMode)
        {
            psi.ArgumentList.Add("-tt");
        }

        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add($"UserKnownHostsFile={_knownHostsPath}");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add("StrictHostKeyChecking=ask");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add("ServerAliveInterval=30");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add("ServerAliveCountMax=3");

        if (_port != 22)
        {
            psi.ArgumentList.Add(_isSftpMode ? "-P" : "-p");
            psi.ArgumentList.Add(_port.ToString());
        }

        if (!string.IsNullOrWhiteSpace(_privateKeyPath) && File.Exists(_privateKeyPath))
        {
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(_privateKeyPath);
        }

        if (_jumpHops.Count > 0)
        {
            var jumpSpecs = new List<string>(_jumpHops.Count);
            foreach (var hop in _jumpHops)
            {
                var userPart = string.IsNullOrWhiteSpace(hop.User) ? "" : $"{hop.User}@";
                var portPart = hop.Port > 0 && hop.Port != 22 ? $":{hop.Port}" : "";
                jumpSpecs.Add($"{userPart}{hop.Host}{portPart}");
            }
            psi.ArgumentList.Add("-J");
            psi.ArgumentList.Add(string.Join(",", jumpSpecs));
        }

        var target = string.IsNullOrWhiteSpace(_username) ? _host : $"{_username}@{_host}";
        psi.ArgumentList.Add(target);

        _process = Process.Start(psi) ?? throw new InvalidOperationException($"Nie udało się uruchomić {fileName}.");
        _process.EnableRaisingEvents = true;
        _process.Exited += (_, _) => Disconnected?.Invoke(L10n.CurrentLanguage switch
        {
            AppLanguage.Polish => $"Proces {exeName} zakończony.",
            AppLanguage.German => $"Prozess {exeName} beendet.",
            AppLanguage.French => $"Processus {exeName} terminé.",
            AppLanguage.Spanish => $"Proceso {exeName} finalizado.",
            _ => $"Process {exeName} exited."
        });

        _readCts = new CancellationTokenSource();
        _ = Task.Run(() => ReadLoopAsync(_process.StandardOutput, _readCts.Token), _readCts.Token);
        _ = Task.Run(() => ReadLoopAsync(_process.StandardError, _readCts.Token), _readCts.Token);

        return Task.CompletedTask;
    }

    private async Task ReadLoopAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[4096];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (read <= 0) break;
                DataReceived?.Invoke(new string(buffer, 0, read));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            DataReceived?.Invoke($"\r\n[OpenSSH error] {ConnectionErrorFormatter.Format(ex)}\r\n");
        }
    }

    public void SendText(string text)
    {
        if (!IsConnected || _process is null || string.IsNullOrEmpty(text)) return;
        _process.StandardInput.Write(text);
        _process.StandardInput.Flush();
    }

    public void SendRaw(byte[] data)
    {
        if (!IsConnected || _process is null || data is null || data.Length == 0) return;
        _process.StandardInput.BaseStream.Write(data, 0, data.Length);
        _process.StandardInput.BaseStream.Flush();
    }

    public void Resize(int cols, int rows)
    {
        // Standardowe przekierowanie stdio w ssh.exe nie przenosi TIOCSWINSZ bez ConPTY.
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _readCts?.Cancel(); } catch { }
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch { }
        _process?.Dispose();
        _readCts?.Dispose();
    }
}