using System.Globalization;
using System.Windows.Data;

namespace PluginSnatch.App;

public sealed class PlatformDisplayConverter : IValueConverter
{
    public static PlatformDisplayConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            null or "" => string.Empty,
            "windows" => "Windows",
            "mac" => "macOS",
            "android" => "Android",
            "linux" => "Linux",
            "ios" => "iOS",
            string platform when platform.Length > 0 =>
                char.ToUpper(platform[0], culture) + platform[1..],
            _ => string.Empty
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
