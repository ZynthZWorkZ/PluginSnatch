using System.Globalization;
using System.Windows.Data;

namespace PluginSnatch.App;

public sealed class EventLogToggleLabelConverter : IValueConverter
{
    public static EventLogToggleLabelConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? "Hide log" : "Show log";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
