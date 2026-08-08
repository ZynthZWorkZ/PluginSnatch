using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PluginSnatch.App.Services;

namespace PluginSnatch.App.Models;

public partial class SearchResultItem : ObservableObject
{
    public required string SourceId { get; init; }

    public required string SourceDisplayName { get; init; }

    public required string Title { get; init; }

    public required string Url { get; init; }

    public string? Description { get; init; }

    public string? ImageUrl { get; init; }

    public required Brush AccentBrush { get; init; }

    public required Brush AccentMutedBrush { get; init; }

    public required Brush CardBackgroundBrush { get; init; }

    public required string SourceInitial { get; init; }

    public required string HostName { get; init; }

    public string? Platform { get; init; }

    public bool SupportsDownloads => SourceId is "appstorrent" or "filecr" or "gmeh" or "4download";

    public ObservableCollection<DownloadLinkItem> DownloadLinks { get; } = [];

    [ObservableProperty]
    private ImageSource? _image;

    [ObservableProperty]
    private bool _isImageLoading;

    [ObservableProperty]
    private bool _imageLoadFailed;

    [ObservableProperty]
    private bool _hasThumbnail;

    [ObservableProperty]
    private bool _isDownloadsExpanded;

    [ObservableProperty]
    private bool _isLoadingDownloads;

    [ObservableProperty]
    private bool _downloadsLoaded;

    [ObservableProperty]
    private string? _downloadError;

    public async Task LoadImageAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ImageUrl))
        {
            await SetImageStateAsync(null, failed: true, loading: false);
            return;
        }

        await SetImageStateAsync(Image, failed: false, loading: true);

        try
        {
            var loaded = await RemoteImageLoader.LoadAsync(ImageUrl, SourceId, cancellationToken)
                .ConfigureAwait(false);
            await SetImageStateAsync(loaded, failed: loaded is null, loading: false);
        }
        catch
        {
            await SetImageStateAsync(null, failed: true, loading: false);
        }
    }

    private Task SetImageStateAsync(ImageSource? image, bool failed, bool loading) =>
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            Image = image;
            ImageLoadFailed = failed;
            IsImageLoading = loading;
            HasThumbnail = image is not null && !failed && !loading;
        }).Task;
}
