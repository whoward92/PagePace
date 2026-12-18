using SkiaSharp;

namespace LastPageBy.App.Controls;

/// <summary>Colours for drawn charts, chosen separately for light and dark rather than flipped.</summary>
/// <param name="Levels">Heatmap steps, from an unread day to a big one.</param>
internal sealed record ChartColors(Color Mark, Color Text, Color Grid, Color Surface, IReadOnlyList<Color> Levels)
{
    private static readonly ChartColors Light = new(
        Color.FromArgb("#00876F"),
        Color.FromArgb("#5E6664"),
        Color.FromArgb("#E3E6E4"),
        Color.FromArgb("#FFFFFF"),
        Ramp("#E9ECEA", "#7DBFAF", "#46998A", "#1A7362", "#0B453A"));

    private static readonly ChartColors Dark = new(
        Color.FromArgb("#2FA891"),
        Color.FromArgb("#A3ACA9"),
        Color.FromArgb("#343C3A"),
        Color.FromArgb("#202625"),
        Ramp("#2E3634", "#1F6457", "#2F8E7C", "#55BBA6", "#A0E6D5"));

    public static ChartColors Current =>
        Application.Current?.RequestedTheme == AppTheme.Dark ? Dark : Light;

    public static SKColor Skia(Color color) => SKColor.Parse(color.ToArgbHex());

    private static Color[] Ramp(params string[] colors) => colors.Select(Color.FromArgb).ToArray();
}
