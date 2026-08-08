using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PluginSnatch.App.Models;
using PluginSnatch.App.Services;
using PluginSnatch.Core;
using PluginSnatch.Sources.Appstorrent;
using PluginSnatch.Sources.FileCr;
using PluginSnatch.Sources.FourDownload;
using PluginSnatch.Sources.GMeh;

namespace PluginSnatch.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public ObservableCollection<InvestigatorEvent> Events { get; } = [];

    public ObservableCollection<SearchResultItem> SearchResults { get; } = [];

    public ObservableCollection<SourceToggleItem> SourceToggles { get; } =
    [
        new SourceToggleItem { Id = "filecr", DisplayName = "FileCR" },
        new SourceToggleItem { Id = "appstorrent", DisplayName = "Appstorrent.ru" },
        new SourceToggleItem { Id = "4download", DisplayName = "4download.net" },
        new SourceToggleItem { Id = "gmeh", DisplayName = "G-MEH" }
    ];

    public IReadOnlyList<SitePreset> Presets { get; } =
    [
        new SitePreset
        {
            Name = "FileCR",
            SearchUrlTemplate = "https://filecr.com/search/?q={query}"
        },
        new SitePreset
        {
            Name = "Appstorrent.ru",
            SearchUrlTemplate = "https://appstorrent.ru/?story={query}&do=search&subaction=search"
        },
        new SitePreset
        {
            Name = "4download.net (homepage)",
            SearchUrlTemplate = "https://4download.net/"
        },
        new SitePreset
        {
            Name = "G-MEH (Windows library)",
            SearchUrlTemplate = "https://g-meh.com/library/windows"
        },
        new SitePreset
        {
            Name = "Custom URL",
            SearchUrlTemplate = "{query}"
        }
    ];

    [ObservableProperty]
    private SitePreset _selectedPreset;

    [ObservableProperty]
    private string _query = "serum";

    [ObservableProperty]
    private string _url = "https://filecr.com/search/?q=serum";

    [ObservableProperty]
    private string _statusText = "Initializing browser…";

    [ObservableProperty]
    private string _sourceSummaryText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchAllCommand))]
    private bool _isSearching;

    [ObservableProperty]
    private int _selectedTabIndex;

    [ObservableProperty]
    private bool _isEventLogVisible = true;

    public bool IsSearchViewVisible => SelectedTabIndex == 0;

    public bool IsInvestigatorViewVisible => SelectedTabIndex == 1;

    public string LogsDirectory => LogExportService.LogsDirectory;

    partial void OnSelectedTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsSearchViewVisible));
        OnPropertyChanged(nameof(IsInvestigatorViewVisible));
    }

    public event Action<string>? NavigateRequested;

    private IPageContentProvider? _pageContentProvider;

    public MainViewModel()
    {
        _selectedPreset = Presets[0];
    }

    public void SetPageContentProvider(IPageContentProvider provider) =>
        _pageContentProvider = provider;

    public void AddEvent(InvestigatorEvent entry) =>
        Events.Insert(0, entry);

    partial void OnSelectedPresetChanged(SitePreset value)
    {
        if (value.Name != "Custom URL")
        {
            ApplyPreset();
        }
    }

    [RelayCommand(CanExecute = nameof(CanSearchAll))]
    private async Task SearchAll()
    {
        if (string.IsNullOrWhiteSpace(Query))
        {
            StatusText = "Enter a search query first.";
            return;
        }

        if (_pageContentProvider is null)
        {
            StatusText = "Browser is not ready yet.";
            return;
        }

        if (!SourceToggles.Any(toggle => toggle.IsEnabled))
        {
            StatusText = "Enable at least one source.";
            return;
        }

        IsSearching = true;
        SearchResults.Clear();
        ResetSourceStatuses();

        StatusText = $"Searching all sources for \"{Query}\"…";
        SourceSummaryText = "Running…";

        try
        {
            using var fileCr = new FileCrSource();
            using var fourDownload = new FourDownloadSource();
            using var gMeh = new GMehSource();
            var appstorrent = new AppstorrentSource(_pageContentProvider);

            var aggregator = new SearchAggregator();
            var progress = new Progress<SourceSearchProgress>(UpdateSourceProgress);
            var outcomes = new List<SourceSearchOutcome>();

            var httpSources = BuildEnabledSources(fileCr, fourDownload, gMeh);
            if (httpSources.Count > 0)
            {
                var httpResults = await aggregator.SearchAsync(httpSources, Query, progress);
                outcomes.AddRange(httpResults.Outcomes);
            }

            if (SourceToggles.Any(toggle => toggle is { IsEnabled: true, Id: "appstorrent" }))
            {
                var webResults = await aggregator.SearchAsync([appstorrent], Query, progress);
                outcomes.AddRange(webResults.Outcomes);
            }

            var aggregated = new AggregatedSearchResult(
                outcomes.SelectMany(outcome => outcome.Results).ToList(),
                outcomes);

            var items = aggregated.Results.Select(ToSearchResultItem).ToList();
            foreach (var item in items)
            {
                SearchResults.Add(item);
            }

            _ = LoadResultImagesAsync(items);

            SourceSummaryText = FormatSourceSummary(aggregated.Outcomes);
            StatusText = $"Search complete — {SearchResults.Count} combined result(s).";
            SelectedTabIndex = 0;
        }
        catch (Exception ex)
        {
            StatusText = "Unified search failed.";
            SourceSummaryText = ex.Message;
            AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.Error,
                Message = $"Unified search failed: {ex.Message}"
            });
        }
        finally
        {
            IsSearching = false;
        }
    }

    private bool CanSearchAll() => !IsSearching;

    [RelayCommand]
    private void ToggleEventLog() =>
        IsEventLogVisible = !IsEventLogVisible;

    [RelayCommand]
    private void OpenResult(SearchResultItem? item)
    {
        if (string.IsNullOrWhiteSpace(item?.Url))
        {
            return;
        }

        SelectedTabIndex = 1;
        StatusText = $"Opening {item.Url}";
        NavigateRequested?.Invoke(item.Url);
    }

    [RelayCommand]
    private async Task FetchDownloads(SearchResultItem? item)
    {
        if (item is null || !item.SupportsDownloads)
        {
            return;
        }

        if (item.SourceId == "appstorrent" && _pageContentProvider is null)
        {
            item.DownloadError = "Browser is not ready yet.";
            return;
        }

        if (item.IsDownloadsExpanded && item.DownloadsLoaded)
        {
            item.IsDownloadsExpanded = false;
            return;
        }

        item.IsDownloadsExpanded = true;

        if (item.DownloadsLoaded || item.IsLoadingDownloads)
        {
            return;
        }

        item.IsLoadingDownloads = true;
        item.DownloadError = null;

        try
        {
            if (!Uri.TryCreate(item.Url, UriKind.Absolute, out var postUri))
            {
                item.DownloadError = "Invalid post URL.";
                return;
            }

            var links = await ResolveDownloadLinksAsync(item.SourceId, postUri);

            item.DownloadLinks.Clear();
            foreach (var link in links)
            {
                item.DownloadLinks.Add(new DownloadLinkItem
                {
                    Label = link.Label,
                    Url = link.Url,
                    HostName = link.Host ?? new Uri(link.Url).Host,
                    AccentBrush = item.AccentBrush
                });
            }

            item.DownloadsLoaded = true;
            if (links.Count == 0)
            {
                item.DownloadError = "No download links found on this page.";
            }
            else
            {
                StatusText = $"Found {links.Count} download link(s) for \"{item.Title}\".";
            }
        }
        catch (Exception ex)
        {
            item.DownloadError = ex.Message;
            StatusText = "Failed to fetch download links.";
            AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.Error,
                Message = $"Download fetch failed: {ex.Message}"
            });
        }
        finally
        {
            item.IsLoadingDownloads = false;
        }
    }

    [RelayCommand]
    private void OpenDownloadLink(DownloadLinkItem? link)
    {
        if (string.IsNullOrWhiteSpace(link?.Url))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(link.Url) { UseShellExecute = true });
        StatusText = $"Opening {link.HostName}";
    }

    [RelayCommand]
    private void CopyDownloadLink(DownloadLinkItem? link)
    {
        if (string.IsNullOrWhiteSpace(link?.Url))
        {
            return;
        }

        Clipboard.SetText(link.Url);
        StatusText = $"Copied {link.HostName} link.";
    }

    [RelayCommand]
    private void ApplyPreset()
    {
        if (string.IsNullOrWhiteSpace(Query))
        {
            StatusText = "Enter a search query first.";
            return;
        }

        Url = SelectedPreset.BuildUrl(Query);
        StatusText = $"Built URL for {SelectedPreset.Name}.";
    }

    [RelayCommand]
    private void Navigate()
    {
        if (string.IsNullOrWhiteSpace(Url))
        {
            StatusText = "URL is empty.";
            return;
        }

        if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            StatusText = "Enter a valid http or https URL.";
            return;
        }

        StatusText = $"Navigating to {Url}";
        NavigateRequested?.Invoke(Url);
    }

    [RelayCommand]
    private async Task TestAdapter()
    {
        if (string.IsNullOrWhiteSpace(Query))
        {
            StatusText = "Enter a query to test the adapter.";
            return;
        }

        var sourceName = SelectedPreset.Name;
        StatusText = $"Testing {sourceName} adapter for \"{Query}\"…";
        AddEvent(new InvestigatorEvent
        {
            Kind = InvestigatorEventKind.Info,
            Message = $"Adapter test started ({sourceName}) for query: {Query}"
        });

        try
        {
            IReadOnlyList<SearchResult> results = sourceName switch
            {
                "FileCR" => await SearchFileCrAsync(),
                "Appstorrent.ru" => await new AppstorrentSource(
                    _pageContentProvider ?? throw new InvalidOperationException(
                        "WebView2 is not ready. Wait for the browser to initialize."))
                    .SearchAsync(Query),
                "4download.net (homepage)" => await SearchFourDownloadAsync(),
                _ => throw new InvalidOperationException(
                    $"No adapter is available for preset \"{sourceName}\" yet.")
            };

            var displayName = sourceName switch
            {
                "FileCR" => "FileCR",
                "Appstorrent.ru" => "Appstorrent.ru",
                "4download.net (homepage)" => "4download.net",
                _ => sourceName
            };

            AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.Info,
                Message = $"{displayName} adapter returned {results.Count} result(s)."
            });

            foreach (var result in results)
            {
                AddEvent(new InvestigatorEvent
                {
                    Kind = InvestigatorEventKind.Info,
                    Message = $"Result: {result.Title}",
                    Url = result.Url
                });
            }

            StatusText = $"Adapter test complete — {results.Count} results.";
        }
        catch (Exception ex)
        {
            AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.Error,
                Message = $"Adapter test failed: {ex.Message}"
            });
            StatusText = "Adapter test failed.";
        }
    }

    [RelayCommand]
    private void SaveLog()
    {
        if (Events.Count == 0)
        {
            StatusText = "Nothing to save — run a search first.";
            return;
        }

        var path = LogExportService.SaveSession(
            SelectedPreset.Name,
            Query,
            Url,
            Events);

        StatusText = $"Log saved: {path}";
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        Directory.CreateDirectory(LogsDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = LogsDirectory,
            UseShellExecute = true
        });
        StatusText = $"Opened {LogsDirectory}";
    }

    [RelayCommand]
    private void ClearLogs()
    {
        if (Events.Count > 0)
        {
            var path = LogExportService.SaveSession(
                SelectedPreset.Name,
                Query,
                Url,
                Events);
            StatusText = $"Log saved before clear: {path}";
        }
        else
        {
            StatusText = "Log cleared.";
        }

        Events.Clear();
    }

    private List<ISearchSource> BuildEnabledSources(
        FileCrSource fileCr,
        FourDownloadSource fourDownload,
        GMehSource gMeh)
    {
        var sources = new List<ISearchSource>();
        foreach (var toggle in SourceToggles.Where(item => item.IsEnabled))
        {
            switch (toggle.Id)
            {
                case "filecr":
                    sources.Add(fileCr);
                    break;
                case "4download":
                    sources.Add(fourDownload);
                    break;
                case "gmeh":
                    sources.Add(gMeh);
                    break;
            }
        }

        return sources;
    }

    private void ResetSourceStatuses()
    {
        foreach (var toggle in SourceToggles)
        {
            toggle.StatusText = toggle.IsEnabled ? "Pending…" : "Disabled";
        }
    }

    private void UpdateSourceProgress(SourceSearchProgress progress)
    {
        var toggle = SourceToggles.FirstOrDefault(item => item.Id == progress.SourceId);
        if (toggle is null)
        {
            return;
        }

        toggle.StatusText = progress.State switch
        {
            SourceSearchState.Running => "Searching…",
            SourceSearchState.Completed => $"Done ({progress.ResultCount})",
            SourceSearchState.Failed => $"Failed: {progress.ErrorMessage}",
            _ => toggle.StatusText
        };
    }

    private static string FormatSourceSummary(IReadOnlyList<SourceSearchOutcome> outcomes) =>
        string.Join("  |  ", outcomes.Select(outcome =>
            outcome.IsSuccess
                ? $"{outcome.DisplayName} ✓ ({outcome.Results.Count})"
                : $"{outcome.DisplayName} ✗ {outcome.ErrorMessage}"));

    private static async Task LoadResultImagesAsync(IReadOnlyList<SearchResultItem> items)
    {
        var tasks = items.Select(item => item.LoadImageAsync());
        await Task.WhenAll(tasks);
    }

    private static SearchResultItem ToSearchResultItem(SearchResult result)
    {
        var theme = SourceTheme.For(result.SourceId);
        var hostName = Uri.TryCreate(result.Url, UriKind.Absolute, out var uri)
            ? uri.Host
            : result.Url;

        return new SearchResultItem
        {
            SourceId = result.SourceId,
            SourceDisplayName = theme.DisplayName,
            Title = result.Title,
            Url = result.Url,
            Description = result.Description,
            ImageUrl = result.ImageUrl,
            AccentBrush = theme.AccentBrush,
            AccentMutedBrush = theme.AccentMutedBrush,
            CardBackgroundBrush = theme.CardGradientBrush,
            SourceInitial = theme.Initial,
            HostName = hostName,
            Platform = result.Platform
        };
    }

    private async Task<IReadOnlyList<SearchResult>> SearchFileCrAsync()
    {
        using var source = new FileCrSource();
        return await source.SearchAsync(Query);
    }

    private async Task<IReadOnlyList<DownloadLink>> ResolveDownloadLinksAsync(
        string sourceId,
        Uri postUri)
    {
        switch (sourceId)
        {
            case "filecr":
                using (var fileCr = new FileCrDownloadResolver())
                {
                    return await fileCr.GetDownloadLinksAsync(postUri);
                }

            case "appstorrent":
                if (_pageContentProvider is null)
                {
                    throw new InvalidOperationException("Browser is not ready yet.");
                }

                var appstorrent = new AppstorrentDownloadResolver(_pageContentProvider);
                return await appstorrent.GetDownloadLinksAsync(postUri);

            case "gmeh":
                using (var gMeh = new GMehDownloadResolver())
                {
                    return await gMeh.GetDownloadLinksAsync(postUri);
                }

            case "4download":
                using (var fourDownload = new FourDownloadDownloadResolver())
                {
                    return await fourDownload.GetDownloadLinksAsync(postUri);
                }

            default:
                throw new NotSupportedException($"Downloads are not supported for \"{sourceId}\".");
        }
    }

    private async Task<IReadOnlyList<SearchResult>> SearchFourDownloadAsync()
    {
        using var source = new FourDownloadSource();
        return await source.SearchAsync(Query);
    }
}
