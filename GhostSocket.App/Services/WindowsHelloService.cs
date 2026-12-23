using System;
using System.Threading;
using System.Threading.Tasks;

namespace GhostSocket.App.Services;

public enum WindowsHelloStatus
{
    Verified,
    NotAvailable,
    Canceled,
    Failed
}

public sealed record WindowsHelloResult(WindowsHelloStatus Status, string Message);

/// <summary>
/// Wrapper na Windows Hello (UserConsentVerifier) ładowany dynamicznie,
/// aby nie wymagać twardej referencji WinRT w projektach bez TFM Windows SDK.
/// </summary>
public static class WindowsHelloService
{
    private const string VerifierTypeName =
        "Windows.Security.Credentials.UI.UserConsentVerifier, Windows.Security.Credentials.UI, ContentType=WindowsRuntime";

    public static async Task<WindowsHelloResult> RequestVerificationAsync(
        string message = "Odblokuj magazyn GhostSocket",
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        try
        {
            var verifierType = Type.GetType(VerifierTypeName, throwOnError: false);
            if (verifierType is null)
            {
                return new WindowsHelloResult(
                    WindowsHelloStatus.NotAvailable,
                    "API Windows Hello (UserConsentVerifier) jest niedostępne w tym środowisku.");
            }

            var checkMethod = verifierType.GetMethod("CheckAvailabilityAsync", Type.EmptyTypes);
            var verifyMethod = verifierType.GetMethod("RequestVerificationAsync", [typeof(string)]);
            if (checkMethod is null || verifyMethod is null)
            {
                return new WindowsHelloResult(
                    WindowsHelloStatus.NotAvailable,
                    "Nie znaleziono metod UserConsentVerifier.");
            }

            var availabilityObj = await AwaitWinRtAsync(checkMethod.Invoke(null, null)).ConfigureAwait(false);
            var availability = availabilityObj?.ToString() ?? "";
            if (!string.Equals(availability, "Available", StringComparison.OrdinalIgnoreCase))
            {
                return new WindowsHelloResult(
                    WindowsHelloStatus.NotAvailable,
                    $"Windows Hello niedostępne: {availability}");
            }

            ct.ThrowIfCancellationRequested();

            var resultObj = await AwaitWinRtAsync(verifyMethod.Invoke(null, [message])).ConfigureAwait(false);
            var resultStr = resultObj?.ToString() ?? "";

            return resultStr switch
            {
                "Verified" => new WindowsHelloResult(WindowsHelloStatus.Verified, "Zweryfikowano przez Windows Hello."),
                "Canceled" => new WindowsHelloResult(WindowsHelloStatus.Canceled, "Weryfikacja Windows Hello została anulowana."),
                _ => new WindowsHelloResult(WindowsHelloStatus.Failed, $"Weryfikacja Windows Hello nie powiodła się: {resultStr}")
            };
        }
        catch (OperationCanceledException)
        {
            return new WindowsHelloResult(WindowsHelloStatus.Canceled, "Weryfikacja została anulowana.");
        }
        catch (Exception ex)
        {
            return new WindowsHelloResult(WindowsHelloStatus.Failed, $"Błąd Windows Hello: {ex.Message}");
        }
    }

    private static async Task<object?> AwaitWinRtAsync(object? asyncOp)
    {
        if (asyncOp is null) return null;
        dynamic dyn = asyncOp;
        return await dyn;
    }
}