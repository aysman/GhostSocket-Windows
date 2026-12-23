using System;
using System.Threading;
using System.Windows;

namespace GhostSocket.App.Services;

/// <summary>
/// Bezpieczne kopiowanie sekretów do schowka z automatycznym czyszczeniem po określonym czasie.
/// Czyści schowek wyłącznie wtedy, gdy nadal zawiera dokładnie skopiowaną wartość.
/// </summary>
public static class SecurePasteboard
{
    public static readonly TimeSpan DefaultClearDelay = TimeSpan.FromSeconds(30);

    private static readonly object Sync = new();
    private static System.Threading.Timer? _clearTimer;
    private static string? _lastCopiedSecret;

    public static void CopySecret(string secret, TimeSpan? clearAfter = null)
    {
        if (string.IsNullOrEmpty(secret)) return;

        var delay = clearAfter ?? DefaultClearDelay;
        RunOnSta(() => System.Windows.Clipboard.SetText(secret));

        lock (Sync)
        {
            _lastCopiedSecret = secret;
            _clearTimer?.Dispose();
            _clearTimer = new System.Threading.Timer(_ => ClearIfUnchanged(secret), null, delay, Timeout.InfiniteTimeSpan);
        }
    }

    public static void ClearNow()
    {
        string? expected;
        lock (Sync)
        {
            expected = _lastCopiedSecret;
            _lastCopiedSecret = null;
            _clearTimer?.Dispose();
            _clearTimer = null;
        }

        if (expected is not null)
        {
            ClearIfUnchanged(expected);
        }
    }

    private static void ClearIfUnchanged(string expected)
    {
        lock (Sync)
        {
            if (!string.Equals(_lastCopiedSecret, expected, StringComparison.Ordinal))
                return;

            _lastCopiedSecret = null;
            _clearTimer?.Dispose();
            _clearTimer = null;
        }

        RunOnSta(() =>
        {
            try
            {
                if (System.Windows.Clipboard.ContainsText() &&
                    string.Equals(System.Windows.Clipboard.GetText(), expected, StringComparison.Ordinal))
                {
                    System.Windows.Clipboard.Clear();
                }
            }
            catch
            {
                // Schowek może być chwilowo zablokowany przez inny proces.
            }
        });
    }

    private static void RunOnSta(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null)
        {
            if (dispatcher.CheckAccess()) action();
            else dispatcher.Invoke(action);
            return;
        }

        action();
    }
}