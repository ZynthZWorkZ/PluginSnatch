using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PluginSnatch.App.Models;

public partial class SourceToggleItem : ObservableObject
{
    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    public Brush AccentBrush => SourceTheme.For(Id).AccentBrush;

    public Brush AccentMutedBrush => SourceTheme.For(Id).AccentMutedBrush;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private string _statusText = "Ready";
}
