using System.Text.Json;
using System.Text.Json.Serialization;
using PluginSnatch.Core;

namespace PluginSnatch.Sources.GMeh;

public sealed class GMehSource : ISearchSource, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly (string CatalogSlug, string PlatformLabel)[] Catalogs =
    [
        ("windows", "windows"),
        ("macos", "mac")
    ];

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public GMehSource(HttpClient? httpClient = null)
    {
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? GMehHttpHelper.CreateHttpClient();
    }

    public string Id => "gmeh";

    public string DisplayName => "G-MEH";

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        await EnsureLibraryAvailableAsync(cancellationToken);

        var terms = query
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(term => term.ToLowerInvariant())
            .ToArray();

        var results = new List<SearchResult>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (catalogSlug, platformLabel) in Catalogs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var plugins = await FetchCatalogAsync(catalogSlug, cancellationToken);
            foreach (var plugin in plugins)
            {
                if (!IsSearchable(plugin) || !MatchesQuery(plugin, terms))
                {
                    continue;
                }

                var url = BuildPluginUrl(catalogSlug, plugin.Key!);
                if (!seenUrls.Add(url))
                {
                    continue;
                }

                results.Add(new SearchResult(
                    SourceId: Id,
                    Title: BuildTitle(plugin),
                    Url: url,
                    Description: TrimDescription(plugin.Description),
                    ImageUrl: null,
                    Platform: platformLabel));
            }
        }

        return results
            .OrderByDescending(result => ScoreMatch(result, terms))
            .ThenBy(result => result.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static async Task<IReadOnlyList<GMehPlugin>> FetchCatalogAsync(
        HttpClient http,
        string catalogSlug,
        CancellationToken cancellationToken = default)
    {
        var uri = new Uri(new Uri(GMehHttpHelper.SiteBaseUrl), $"api/library/plugins/{catalogSlug}");
        var referer = new Uri(new Uri(GMehHttpHelper.SiteBaseUrl), $"library/{catalogSlug}");
        var json = await GMehHttpHelper.GetStringAsync(http, uri, referer, cancellationToken);
        return JsonSerializer.Deserialize<List<GMehPlugin>>(json, JsonOptions) ?? [];
    }

    internal static bool IsSearchable(GMehPlugin plugin) =>
        !plugin.Disabled &&
        plugin.Hidden is not true &&
        !string.IsNullOrWhiteSpace(plugin.Key) &&
        !string.IsNullOrWhiteSpace(plugin.Title);

    internal static bool MatchesQuery(GMehPlugin plugin, IReadOnlyList<string> terms)
    {
        if (terms.Count == 0)
        {
            return true;
        }

        var haystack = string.Join(
            ' ',
            plugin.Title,
            plugin.Author,
            plugin.Key,
            plugin.Version,
            plugin.Description,
            string.Join(' ', plugin.Categories ?? [])).ToLowerInvariant();

        return terms.All(term => haystack.Contains(term, StringComparison.Ordinal));
    }

    internal static int ScoreMatch(SearchResult result, IReadOnlyList<string> terms)
    {
        var title = result.Title.ToLowerInvariant();
        var score = 0;

        foreach (var term in terms)
        {
            if (title.Contains(term, StringComparison.Ordinal))
            {
                score += term.Length >= 4 && title.StartsWith(term, StringComparison.Ordinal) ? 12 : 6;
            }
        }

        return score;
    }

    internal static string BuildTitle(GMehPlugin plugin)
    {
        var title = plugin.Title!.Trim();

        if (!string.IsNullOrWhiteSpace(plugin.Version))
        {
            return $"{title} {plugin.Version.Trim()}";
        }

        return title;
    }

    internal static string? TrimDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var trimmed = description.Trim();
        return trimmed.Length <= 240 ? trimmed : $"{trimmed[..237]}…";
    }

    internal static string BuildPluginUrl(string catalogSlug, string key) =>
        $"{GMehHttpHelper.SiteBaseUrl}library/{catalogSlug.Trim('/')}/{key.Trim('/')}/";

    private async Task EnsureLibraryAvailableAsync(CancellationToken cancellationToken)
    {
        var uri = new Uri(new Uri(GMehHttpHelper.SiteBaseUrl), "api/library/freeze-status");
        var json = await GMehHttpHelper.GetStringAsync(_http, uri, cancellationToken: cancellationToken);
        var status = JsonSerializer.Deserialize<GMehFreezeStatusResponse>(json, JsonOptions);

        if (status?.Status?.Plugins?.Frozen == true)
        {
            throw new InvalidOperationException("G-MEH plugin library is temporarily frozen.");
        }
    }

    private async Task<IReadOnlyList<GMehPlugin>> FetchCatalogAsync(
        string catalogSlug,
        CancellationToken cancellationToken) =>
        await FetchCatalogAsync(_http, catalogSlug, cancellationToken);

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }

    internal sealed class GMehPlugin
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("key")]
        public string? Key { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("author")]
        public string? Author { get; init; }

        [JsonPropertyName("description")]
        public string? Description { get; init; }

        [JsonPropertyName("version")]
        public string? Version { get; init; }

        [JsonPropertyName("disabled")]
        public bool Disabled { get; init; }

        [JsonPropertyName("hidden")]
        public bool? Hidden { get; init; }

        [JsonPropertyName("platform")]
        public string? Platform { get; init; }

        [JsonPropertyName("categories")]
        public List<string>? Categories { get; init; }
    }

    private sealed class GMehFreezeStatusResponse
    {
        [JsonPropertyName("status")]
        public GMehFreezeStatus? Status { get; init; }
    }

    private sealed class GMehFreezeStatus
    {
        [JsonPropertyName("plugins")]
        public GMehFreezeFlag? Plugins { get; init; }
    }

    private sealed class GMehFreezeFlag
    {
        [JsonPropertyName("frozen")]
        public bool Frozen { get; init; }
    }
}
