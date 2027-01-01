using System.Collections.Concurrent;
using System.Windows.Media;

namespace GhostSocket.App;

/// <summary>
/// Thread-safe cache of frozen SolidColorBrush instances to avoid repeated WPF allocations.
/// </summary>
internal static class ThemeBrushes
{
    private static readonly ConcurrentDictionary<uint, SolidColorBrush> Cache = new();

    public static SolidColorBrush Rgb(byte r, byte g, byte b) => Argb(0xFF, r, g, b);

    public static SolidColorBrush Argb(byte a, byte r, byte g, byte b)
    {
        uint key = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        return Cache.GetOrAdd(key, static k =>
        {
            var color = System.Windows.Media.Color.FromArgb(
                (byte)(k >> 24),
                (byte)(k >> 16),
                (byte)(k >> 8),
                (byte)k);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        });
    }
}