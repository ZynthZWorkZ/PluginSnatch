using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PluginSnatch.App.Models;

public partial class DownloadLinkItem : ObservableObject
{
    public required string Label { get; init; }

    public required string Url { get; init; }

    public required string HostName { get; init; }

    public required Brush AccentBrush { get; init; }
}
