using System.Windows.Media;

namespace PluginSnatch.App.Models;

public sealed class SourceTheme
{
    public required string SourceId { get; init; }

    public required string DisplayName { get; init; }

    public required string Initial { get; init; }

    public required Color Accent { get; init; }

    public required Color AccentMuted { get; init; }

    public required Color CardTop { get; init; }

    public required Color CardBottom { get; init; }

    public Brush AccentBrush => Freeze(new SolidColorBrush(Accent));

    public Brush AccentMutedBrush => Freeze(new SolidColorBrush(AccentMuted));

    public Brush CardGradientBrush => Freeze(new LinearGradientBrush(
        CardTop,
        CardBottom,
        new System.Windows.Point(0, 0),
        new System.Windows.Point(0, 1)));

    public static SourceTheme For(string sourceId) =>
        sourceId switch
        {
            "filecr" => FileCr,
            "appstorrent" => Appstorrent,
            "4download" => FourDownload,
            "gmeh" => GMeh,
            _ => Default
        };

    public static SourceTheme FileCr { get; } = new()
    {
        SourceId = "filecr",
        DisplayName = "FileCR",
        Initial = "F",
        Accent = ColorFromHex("#FF6B35"),
        AccentMuted = ColorFromHex("#3D2A22"),
        CardTop = ColorFromHex("#2A2420"),
        CardBottom = ColorFromHex("#221E1C")
    };

    public static SourceTheme Appstorrent { get; } = new()
    {
        SourceId = "appstorrent",
        DisplayName = "Appstorrent.ru",
        Initial = "A",
        Accent = ColorFromHex("#30D158"),
        AccentMuted = ColorFromHex("#1E3324"),
        CardTop = ColorFromHex("#1F2A22"),
        CardBottom = ColorFromHex("#1A221E")
    };

    public static SourceTheme FourDownload { get; } = new()
    {
        SourceId = "4download",
        DisplayName = "4download.net",
        Initial = "4",
        Accent = ColorFromHex("#0A84FF"),
        AccentMuted = ColorFromHex("#1A2838"),
        CardTop = ColorFromHex("#1E242C"),
        CardBottom = ColorFromHex("#1A1F26")
    };

    public static SourceTheme GMeh { get; } = new()
    {
        SourceId = "gmeh",
        DisplayName = "G-MEH",
        Initial = "G",
        Accent = ColorFromHex("#BF5AF2"),
        AccentMuted = ColorFromHex("#2E2438"),
        CardTop = ColorFromHex("#262030"),
        CardBottom = ColorFromHex("#201A28")
    };

    public static SourceTheme Default { get; } = new()
    {
        SourceId = "unknown",
        DisplayName = "Unknown",
        Initial = "?",
        Accent = ColorFromHex("#8E8E93"),
        AccentMuted = ColorFromHex("#2C2C2E"),
        CardTop = ColorFromHex("#2C2C2E"),
        CardBottom = ColorFromHex("#242426")
    };

    private static Color ColorFromHex(string hex) =>
        (Color)ColorConverter.ConvertFromString(hex)!;

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush Freeze(LinearGradientBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
