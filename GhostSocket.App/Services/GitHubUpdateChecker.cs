using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace GhostSocket.App.Services;

public sealed record UpdateCheckResult(
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string? DownloadUrl,
    string? ReleaseNotes);

public static class GitHubUpdateChecker
{
    private const string RepoApiUrl = "https://api.github.com/repos/aysman/GhostSocket-Windows/releases/latest";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    static GitHubUpdateChecker()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("GhostSocket-Windows");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static Version GetCurrentVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is null ? new Version(1, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public static string GetCurrentVersionString()
    {
        var v = GetCurrentVersion();
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }

    public static async Task<UpdateCheckResult?> CheckForUpdatesAsync()
    {
        try
        {
            using var resp = await Http.GetAsync(RepoApiUrl).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            await using var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
            var root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
            string htmlUrl = root.TryGetProperty("html_url", out var h) ? (h.GetString() ?? "https://github.com/aysman/GhostSocket-Windows/releases") : "https://github.com/aysman/GhostSocket-Windows/releases";
            string? body = root.TryGetProperty("body", out var b) ? b.GetString() : null;

            string? zipUrl = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                var firstZip = assets.EnumerateArray()
                    .Select(a => a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null)
                    .FirstOrDefault(u => !string.IsNullOrEmpty(u) && u.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
                zipUrl = firstZip;
            }

            string cleanTag = tagName.Trim().TrimStart('v', 'V');
            if (!Version.TryParse(cleanTag, out var latest))
            {
                // Jeśli tag ma np. format "1.2", uzupełnij do 3 segmentów
                var parts = cleanTag.Split('.');
                if (parts.Length == 2 && Version.TryParse($"{cleanTag}.0", out var latest2))
                    latest = latest2;
                else
                    return null;
            }

            var current = GetCurrentVersion();
            var latestNormalized = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
            bool available = latestNormalized > current;

            return new UpdateCheckResult(
                UpdateAvailable: available,
                CurrentVersion: GetCurrentVersionString(),
                LatestVersion: $"{latestNormalized.Major}.{latestNormalized.Minor}.{latestNormalized.Build}",
                ReleaseUrl: htmlUrl,
                DownloadUrl: zipUrl,
                ReleaseNotes: body);
        }
        catch
        {
            return null;
        }
    }

    public static void OpenUrl(string url)
    {
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch { }
    }
}