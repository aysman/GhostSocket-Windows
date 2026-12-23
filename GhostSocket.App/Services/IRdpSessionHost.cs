using System;
using System.Threading;
using System.Threading.Tasks;

namespace GhostSocket.App.Services;

public enum RdpBackendKind
{
    FreeRdp3,
    ActiveXFallback
}

public enum RdpSessionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting,
    Disconnecting,
    Faulted
}

public sealed class RdpSessionOptions
{
    public required string Host { get; init; }
    public int Port { get; init; } = 3389;
    public string Username { get; init; } = "";
    public string Password { get; init; } = "";
    public string Domain { get; init; } = "";
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    public int ColorDepth { get; init; } = 32;
    public bool SmartSize { get; init; } = true;
    public bool FitToWindow { get; init; } = true;
    public string? GatewayHost { get; init; }
    public int GatewayPort { get; init; } = 443;
}

public interface IRdpSessionHost : IAsyncDisposable
{
    RdpBackendKind Backend { get; }
    RdpSessionState State { get; }
    bool IsConnected { get; }

    event EventHandler<RdpSessionState>? StateChanged;
    event EventHandler<string>? StatusMessage;
    event EventHandler<Exception>? ErrorOccurred;

    Task ConnectAsync(RdpSessionOptions options, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task ResizeAsync(int width, int height, CancellationToken ct = default);
    Task SendCtrlAltDelAsync(CancellationToken ct = default);
}