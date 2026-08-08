using System.Globalization;
using System.Windows.Data;

namespace PluginSnatch.App;

public sealed class DownloadsButtonLabelConverter : IValueConverter
{
    public static DownloadsButtonLabelConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? "Hide" : "Download";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
