using System;
using System.Collections.Generic;
using System.IO;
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
    private readonly IReadOnlyList<ConnectionHop> _jumpHops;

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
        IReadOnlyList<ConnectionHop>? jumpHops = null)
    {
        _host = host;
        _port = port > 0 ? port : 22;
        _username = username;
        _password = password;
        _jumpHops = jumpHops ?? Array.Empty<ConnectionHop>();
    }

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            string connectHost = _host;
            int connectPort = _port;

            // Establish SSH jump-host chain from outermost bastion to target
            foreach (var hop in _jumpHops)
            {
                DataReceived?.Invoke($"\x1b[90m[JumpHost] Connecting to {hop.Spec}...\x1b[0m\r\n");
                var hopClient = new SshClient(connectHost, connectPort, hop.User, hop.Password);
                hopClient.HostKeyReceived += (_, e) => e.CanTrust = true;
                hopClient.Connect();
                _jumpClients.Add(hopClient);

                var fwd = new ForwardedPortLocal("127.0.0.1", 0, hop.Host, (uint)(hop.Port > 0 ? hop.Port : 22));
                hopClient.AddForwardedPort(fwd);
                fwd.Start();
                _forwardedPorts.Add(fwd);

                connectHost = "127.0.0.1";
                connectPort = (int)fwd.BoundPort;
            }

            DataReceived?.Invoke($"\x1b[90m[SSH] Connecting to {_username}@{_host}:{_port}...\x1b[0m\r\n");
            var client = new SshClient(connectHost, connectPort, _username, _password);
            client.KeepAliveInterval = TimeSpan.FromSeconds(20);
            client.HostKeyReceived += (_, e) => e.CanTrust = true;
            client.ErrorOccurred += (_, e) => Disconnected?.Invoke(e.Exception.Message);
            client.Connect();
            _targetClient = client;

            var modes = new Dictionary<TerminalModes, uint>
            {
                { TerminalModes.ECHO, 53 }
            };
            _shellStream = client.CreateShellStream("xterm-256color", 120, 36, 960, 576, 65536, modes);
            _readCts = new CancellationTokenSource();
            _ = Task.Run(() => ReadLoopAsync(_shellStream, _readCts.Token));
        }, ct);
    }

    private async Task ReadLoopAsync(ShellStream stream, CancellationToken ct)
    {
        byte[] buffer = new byte[8192];
        try
        {
            while (!ct.IsCancellationRequested && _targetClient?.IsConnected == true)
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
            Disconnected?.Invoke(ex.Message);
            return;
        }

        Disconnected?.Invoke("SSH session closed.");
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
        if (_shellStream is null || !IsConnected) return;
        try
        {
            _shellStream.ChangeWindowSize((uint)Math.Max(20, cols), (uint)Math.Max(5, rows), 0, 0);
        }
        catch { /* Ignore resize race condition */ }
    }

    public void Dispose()
    {
        _readCts?.Cancel();
        try { _shellStream?.Dispose(); } catch { }
        try { _targetClient?.Disconnect(); _targetClient?.Dispose(); } catch { }
        foreach (var fwd in _forwardedPorts)
        {
            try { fwd.Stop(); fwd.Dispose(); } catch { }
        }
        for (int i = _jumpClients.Count - 1; i >= 0; i--)
        {
            try { _jumpClients[i].Disconnect(); _jumpClients[i].Dispose(); } catch { }
        }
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
        DataReceived?.Invoke($"\x1b[90m[Telnet] Connecting to {_host}:{_port}...\x1b[0m\r\n");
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
            Disconnected?.Invoke(ex.Message);
            return;
        }
        Disconnected?.Invoke("Telnet connection closed.");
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
