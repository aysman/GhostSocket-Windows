using System;
using GhostSocket.App.Services;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GhostSocket.Core;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace GhostSocket.App.Services;

public interface ITerminalTransport : IDisposable
{
    event Action<string>? DataReceived;
    event Action<string>? Disconnected;
    bool IsConnected { get; }
    Task ConnectAsync(CancellationToken ct = default);
    void SendText(string text);
    void SendRaw(byte[] data);
    void Resize(int cols, int rows);
}

public sealed class SshSessionClient : ITerminalTransport
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _username;
    private readonly string _password;
    private readonly string? _privateKeyPath;
    private readonly IReadOnlyList<ConnectionHop> _jumpHops;
    private readonly SshKnownHostsStore _knownHosts;
    private readonly Func<HostKeyCheckResult, bool>? _confirmHostKey;

    private readonly List<SshClient> _jumpClients = new();
    private readonly List<ForwardedPortLocal> _forwardedPorts = new();
    private SshClient? _targetClient;
    private ShellStream? _shellStream;
    private CancellationTokenSource? _readCts;

    public event Action<string>? DataReceived;
    public event Action<string>? Disconnected;

    public bool IsConnected => _targetClient?.IsConnected == true;

    public SshSessionClient(
        string host,
        int port,
        string username,
        string password,
        IReadOnlyList<ConnectionHop>? jumpHops = null,
        string? privateKeyPath = null,
        SshKnownHostsStore? knownHosts = null,
        Func<HostKeyCheckResult, bool>? confirmHostKey = null)
    {
        _host = host;
        _port = port > 0 ? port : 22;
        _username = username;
        _password = password;
        _privateKeyPath = string.IsNullOrWhiteSpace(privateKeyPath) ? null : privateKeyPath;
        _jumpHops = jumpHops ?? Array.Empty<ConnectionHop>();
        _knownHosts = knownHosts ?? SshKnownHostsStore.Shared;
        _confirmHostKey = confirmHostKey;
    }

    private SshClient CreateSshClient(
        string dialHost,
        int dialPort,
        string username,
        string password,
        string? privateKeyPath,
        string logicalHost,
        int logicalPort)
    {
        var authMethods = new List<AuthenticationMethod>();
        if (!string.IsNullOrWhiteSpace(privateKeyPath) && File.Exists(privateKeyPath))
        {
            var keyFile = string.IsNullOrEmpty(password)
                ? new PrivateKeyFile(privateKeyPath)
                : new PrivateKeyFile(privateKeyPath, password);
            authMethods.Add(new PrivateKeyAuthenticationMethod(username, keyFile));
        }
        if (!string.IsNullOrEmpty(password) || authMethods.Count == 0)
        {
            authMethods.Add(new PasswordAuthenticationMethod(username, password));
        }

        var connInfo = new ConnectionInfo(dialHost, dialPort, username, authMethods.ToArray());
        var client = new SshClient(connInfo)
        {
            KeepAliveInterval = TimeSpan.FromSeconds(20)
        };

        client.HostKeyReceived += (_, e) =>
        {
            var check = _knownHosts.CheckHostKey(logicalHost, logicalPort, e.HostKeyName, e.HostKey);
            switch (check.Status)
            {
                case HostKeyTrustStatus.Matched:
                    e.CanTrust = true;
                    break;

                case HostKeyTrustStatus.FirstSeen:
                {
                    bool accepted = _confirmHostKey?.Invoke(check) ?? false;
                    if (accepted)
                        _knownHosts.TrustNew(logicalHost, logicalPort, e.HostKeyName, e.HostKey);
                    e.CanTrust = accepted;
                    break;
                }

                case HostKeyTrustStatus.Changed:
                {
                    bool accepted = _confirmHostKey?.Invoke(check) ?? false;
                    if (accepted)
                        _knownHosts.ReplaceTrusted(logicalHost, logicalPort, e.HostKeyName, e.HostKey);
                    e.CanTrust = accepted;
                    break;
                }

                default:
                    e.CanTrust = false;
                    break;
            }
        };

        return client;
    }

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            int prevBoundPort = 0;

            for (int i = 0; i < _jumpHops.Count; i++)
            {
                var hop = _jumpHops[i];
                int hopPort = hop.Port > 0 ? hop.Port : 22;
                string dialHost = i == 0 ? hop.Host : "127.0.0.1";
                int dialPort = i == 0 ? hopPort : prevBoundPort;

                DataReceived?.Invoke($"\x1b[90m[JumpHost {i + 1}/{_jumpHops.Count}] " + (L10n.CurrentLanguage switch { AppLanguage.Polish => $"Łączenie z {hop.Spec}...", AppLanguage.German => $"Verbinde mit {hop.Spec}...", AppLanguage.French => $"Connexion à {hop.Spec}...", AppLanguage.Spanish => $"Conectando a {hop.Spec}...", _ => $"Connecting to {hop.Spec}..." }) + "\x1b[0m\r\n");
                var hopClient = CreateSshClient(dialHost, dialPort, hop.User, hop.Password, hop.PrivateKeyPath, hop.Host, hopPort);
                hopClient.Connect();
                _jumpClients.Add(hopClient);

                string nextHost = (i + 1 < _jumpHops.Count) ? _jumpHops[i + 1].Host : _host;
                uint nextPort = (uint)((i + 1 < _jumpHops.Count)
                    ? (_jumpHops[i + 1].Port > 0 ? _jumpHops[i + 1].Port : 22)
                    : _port);

                var fwd = new ForwardedPortLocal("127.0.0.1", 0, nextHost, nextPort);
                hopClient.AddForwardedPort(fwd);
                fwd.Start();
                _forwardedPorts.Add(fwd);
                prevBoundPort = (int)fwd.BoundPort;
            }

            string targetDialHost = _jumpHops.Count == 0 ? _host : "127.0.0.1";
            int targetDialPort = _jumpHops.Count == 0 ? _port : prevBoundPort;

            DataReceived?.Invoke("\x1b[90m[SSH] " + (L10n.CurrentLanguage switch { AppLanguage.Polish => $"Łączenie z {_username}@{_host}:{_port}...", AppLanguage.German => $"Verbinde mit {_username}@{_host}:{_port}...", AppLanguage.French => $"Connexion à {_username}@{_host}:{_port}...", AppLanguage.Spanish => $"Conectando a {_username}@{_host}:{_port}...", _ => $"Connecting to {_username}@{_host}:{_port}..." }) + "\x1b[0m\r\n");
            var client = CreateSshClient(targetDialHost, targetDialPort, _username, _password, _privateKeyPath, _host, _port);
            client.ErrorOccurred += (_, e) => Disconnected?.Invoke(ConnectionErrorFormatter.Format(e.Exception));
            client.Connect();
            _targetClient = client;

            var modes = new Dictionary<TerminalModes, uint>();
            _shellStream = client.CreateShellStream("xterm-256color", 120, 36, 960, 576, 65536, modes);
            _readCts = new CancellationTokenSource();
            _ = Task.Run(() => ReadLoopAsync(_shellStream, _readCts.Token));
        }, ct);
    }

    private async Task ReadLoopAsync(ShellStream stream, CancellationToken ct)
    {
        var buffer = new byte[4096];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int n = await stream.ReadAsync(buffer, 0, buffer.Length, ct);
                if (n <= 0) break;
                string text = Encoding.UTF8.GetString(buffer, 0, n);
                DataReceived?.Invoke(text);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Disconnected?.Invoke(ConnectionErrorFormatter.Format(ex));
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                Disconnected?.Invoke(ConnectionErrorFormatter.FormatReason("Session closed"));
        }
    }

    public void SendText(string text)
    {
        if (_shellStream is null || !IsConnected) return;
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        _shellStream.Write(bytes, 0, bytes.Length);
        _shellStream.Flush();
    }

    public void SendRaw(byte[] data)
    {
        if (_shellStream is null || !IsConnected) return;
        _shellStream.Write(data, 0, data.Length);
        _shellStream.Flush();
    }

    public void Resize(int cols, int rows)
    {
        // Renci.SshNet ShellStream does not expose runtime PTY resize on all versions
    }

    public void Dispose()
    {
        try { _readCts?.Cancel(); } catch { }
        try { _shellStream?.Dispose(); } catch { }
        try { _targetClient?.Disconnect(); _targetClient?.Dispose(); } catch { }
        foreach (var fwd in _forwardedPorts)
        {
            try { fwd.Stop(); fwd.Dispose(); } catch { }
        }
        foreach (var jc in _jumpClients)
        {
            try { jc.Disconnect(); jc.Dispose(); } catch { }
        }
        _forwardedPorts.Clear();
        _jumpClients.Clear();
        _readCts?.Dispose();
    }
}
public sealed class TelnetSessionClient : ITerminalTransport
{
    private readonly string _host;
    private readonly int _port;
    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private CancellationTokenSource? _cts;

    public event Action<string>? DataReceived;
    public event Action<string>? Disconnected;
    public bool IsConnected => _tcp?.Connected == true;

    public TelnetSessionClient(string host, int port)
    {
        _host = host;
        _port = port > 0 ? port : 23;
    }

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        DataReceived?.Invoke("\x1b[90m[Telnet] " + (L10n.CurrentLanguage switch { AppLanguage.Polish => $"Łączenie z {_host}:{_port}...", AppLanguage.German => $"Verbinde mit {_host}:{_port}...", AppLanguage.French => $"Connexion à {_host}:{_port}...", AppLanguage.Spanish => $"Conectando a {_host}:{_port}...", _ => $"Connecting to {_host}:{_port}..." }) + "\x1b[0m\r\n");
        _tcp = new TcpClient();
        await _tcp.ConnectAsync(_host, _port, ct);
        _stream = _tcp.GetStream();
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ReadLoopAsync(_stream, _cts.Token));
    }

    private async Task ReadLoopAsync(NetworkStream stream, CancellationToken ct)
    {
        byte[] buf = new byte[4096];
        var clean = new MemoryStream();
        try
        {
            while (!ct.IsCancellationRequested && _tcp?.Connected == true)
            {
                int n = await stream.ReadAsync(buf, 0, buf.Length, ct);
                if (n <= 0) break;

                clean.SetLength(0);
                int i = 0;
                while (i < n)
                {
                    if (buf[i] == 255 && i + 2 < n) // IAC negotiation
                    {
                        byte cmd = buf[i + 1];
                        byte opt = buf[i + 2];
                        if (cmd == 253) // DO -> WILL for ECHO(1)/SGA(3)/NAWS(31), else WONT
                        {
                            byte reply = opt is 1 or 3 or 31 ? (byte)251 : (byte)252;
                            stream.Write([255, reply, opt], 0, 3);
                        }
                        else if (cmd == 251) // WILL -> DO for ECHO(1)/SGA(3)
                        {
                            byte reply = opt is 1 or 3 ? (byte)253 : (byte)254;
                            stream.Write([255, reply, opt], 0, 3);
                        }
                        i += 3;
                        continue;
                    }
                    clean.WriteByte(buf[i]);
                    i++;
                }

                if (clean.Length > 0)
                {
                    DataReceived?.Invoke(Encoding.UTF8.GetString(clean.GetBuffer(), 0, (int)clean.Length));
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Disconnected?.Invoke(ConnectionErrorFormatter.Format(ex));
            return;
        }
        Disconnected?.Invoke(ConnectionErrorFormatter.FormatReason("Telnet connection closed."));
    }

    public void SendText(string text)
    {
        if (_stream is null || !IsConnected) return;
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        _stream.Write(bytes, 0, bytes.Length);
        _stream.Flush();
    }

    public void SendRaw(byte[] data)
    {
        if (_stream is null || !IsConnected) return;
        _stream.Write(data, 0, data.Length);
        _stream.Flush();
    }

    public void Resize(int cols, int rows)
    {
        if (_stream is null || !IsConnected) return;
        try
        {
            // IAC SB NAWS width[2] height[2] IAC SE
            byte[] naws =
            [
                255, 250, 31,
                (byte)(cols >> 8), (byte)(cols & 0xFF),
                (byte)(rows >> 8), (byte)(rows & 0xFF),
                255, 240
            ];
            _stream.Write(naws, 0, naws.Length);
        }
        catch { }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { _stream?.Dispose(); } catch { }
        try { _tcp?.Close(); _tcp?.Dispose(); } catch { }
    }
}
