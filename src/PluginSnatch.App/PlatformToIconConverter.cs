using System.Globalization;
using System.Windows.Data;
using MaterialDesignThemes.Wpf;

namespace PluginSnatch.App;

public sealed class PlatformToIconConverter : IValueConverter
{
    public static PlatformToIconConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            "windows" => PackIconKind.MicrosoftWindows,
            "mac" => PackIconKind.Apple,
            "android" => PackIconKind.Android,
            "linux" => PackIconKind.Linux,
            "ios" => PackIconKind.Apple,
            _ => PackIconKind.Monitor
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
