using System;
using System.Threading;
using System.Threading.Tasks;

namespace GhostSocket.App.Services;

public sealed class FreeRdpSessionHost : IRdpSessionHost
{
    private RdpCoreNative? _native;
    private RdpSessionState _state = RdpSessionState.Disconnected;
    private int _disposed;

    public RdpBackendKind Backend => RdpBackendKind.FreeRdp3;
    public RdpSessionState State => _state;
    public bool IsConnected => _state == RdpSessionState.Connected;

    public event EventHandler<RdpSessionState>? StateChanged;
    public event EventHandler<string>? StatusMessage;
    public event EventHandler<Exception>? ErrorOccurred;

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
                _native = RdpCoreNative.LoadAndVerify();
                var abi = _native.AbiInfo;
                StatusMessage?.Invoke(this, $"Załadowano RDPCore.dll (ABI v{abi.AbiVersion}, structSize={abi.StructSize})");

                ct.ThrowIfCancellationRequested();

                // Podstawowy szkielet sesji P3: kolejne kroki podepną callbacki ramki BGRA32,
                // wejście klawiatury/myszy oraz dynamiczny resize DISP.
                SetState(RdpSessionState.Connected);
                StatusMessage?.Invoke(this, $"Sesja FreeRDP 3 gotowa dla {options.Host}:{options.Port}");
            }
            catch (Exception ex)
            {
                SetState(RdpSessionState.Faulted);
                ErrorOccurred?.Invoke(this, ex);
                throw;
            }
        }, ct);
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_state is RdpSessionState.Disconnected or RdpSessionState.Disconnecting)
            return Task.CompletedTask;

        SetState(RdpSessionState.Disconnecting);
        try
        {
            _native?.Dispose();
            _native = null;
        }
        finally
        {
            SetState(RdpSessionState.Disconnected);
            StatusMessage?.Invoke(this, "Sesja FreeRDP 3 rozłączona.");
        }

        return Task.CompletedTask;
    }

    public Task ResizeAsync(int width, int height, CancellationToken ct = default)
    {
        if (!IsConnected) return Task.CompletedTask;
        StatusMessage?.Invoke(this, $"Żądanie zmiany rozdzielczości RDP: {width}x{height}");
        return Task.CompletedTask;
    }

    public Task SendCtrlAltDelAsync(CancellationToken ct = default)
    {
        if (!IsConnected) return Task.CompletedTask;
        StatusMessage?.Invoke(this, "Wysłano sekwencję Ctrl+Alt+Del (szkielet P3).");
        return Task.CompletedTask;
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
    }
}