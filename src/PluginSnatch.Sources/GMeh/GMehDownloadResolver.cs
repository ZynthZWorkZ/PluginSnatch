using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PluginSnatch.Core;

namespace PluginSnatch.Sources.GMeh;

public sealed partial class GMehDownloadResolver : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public GMehDownloadResolver(HttpClient? httpClient = null)
    {
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? GMehHttpHelper.CreateHttpClient();
    }

    public async Task<IReadOnlyList<DownloadLink>> GetDownloadLinksAsync(
        Uri postUrl,
        CancellationToken cancellationToken = default)
    {
        if (!TryParsePluginUrl(postUrl, out var catalogSlug, out var pluginKey))
        {
            throw new InvalidOperationException($"Not a G-MEH plugin URL: {postUrl}");
        }

        var plugin = await FindPluginAsync(catalogSlug, pluginKey, cancellationToken)
            ?? throw new InvalidOperationException("Could not find this plugin in the G-MEH library catalog.");

        var filesResponse = await FetchPluginFilesAsync(plugin.Id!, postUrl, cancellationToken);
        if (filesResponse.Files is null || filesResponse.Files.Count == 0)
        {
            return [];
        }

        var html = await GMehHttpHelper.GetStringAsync(_http, postUrl, postUrl, cancellationToken);

        var results = new List<DownloadLink>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in filesResponse.Files.OrderByDescending(file => file.Latest).ThenByDescending(file => file.Version))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(file.Id) ||
                !TryFindStorageKey(html, file.Id, out var storageKey))
            {
                continue;
            }

            var resolved = await ResolveDownloadUrlAsync(file.Id, storageKey, postUrl, cancellationToken);
            if (resolved is null || !seenUrls.Add(resolved))
            {
                continue;
            }

            results.Add(ToDownloadLink(file, resolved));
            await Task.Delay(100, cancellationToken);
        }

        return results;
    }

    internal static bool TryParsePluginUrl(Uri postUrl, out string catalogSlug, out string pluginKey)
    {
        catalogSlug = string.Empty;
        pluginKey = string.Empty;

        if (!postUrl.Host.Contains("g-meh.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = postUrl.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (segments.Length < 3 ||
            !segments[0].Equals("library", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        catalogSlug = NormalizeCatalogSlug(segments[1]);
        pluginKey = segments[2];
        return !string.IsNullOrWhiteSpace(catalogSlug) && !string.IsNullOrWhiteSpace(pluginKey);
    }

    internal static string NormalizeCatalogSlug(string slug) =>
        slug.Trim().ToLowerInvariant() switch
        {
            "mac" => "macos",
            _ => slug.Trim().ToLowerInvariant()
        };

    internal static bool TryFindStorageKey(string html, string fileId, out string storageKey)
    {
        storageKey = string.Empty;

        if (string.IsNullOrWhiteSpace(fileId))
        {
            return false;
        }

        var normalized = html.Replace("\\\"", "\"", StringComparison.Ordinal);
        var pattern = $"\"id\":\"{Regex.Escape(fileId)}\".*?\"link\":\"(?<link>https://[^\"]+)\"";
        var match = Regex.Match(normalized, pattern, RegexOptions.Singleline | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return false;
        }

        var link = match.Groups["link"].Value;
        return IsPluginFileLink(fileId, link) && TryExtractStorageKey(link, out storageKey);
    }

    internal static IReadOnlyDictionary<string, string> ParseStorageKeys(string html)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        var normalized = html.Replace("\\\"", "\"", StringComparison.Ordinal);

        foreach (Match match in DownloadLinkRegex().Matches(normalized))
        {
            var fileId = match.Groups["id"].Value;
            var link = match.Groups["link"].Value;
            if (!IsPluginFileLink(fileId, link))
            {
                continue;
            }

            if (TryExtractStorageKey(link, out var storageKey))
            {
                keys[fileId] = storageKey;
            }
        }

        return keys;
    }

    internal static bool IsPluginFileLink(string fileId, string link) =>
        fileId.StartsWith("cm", StringComparison.Ordinal) &&
        fileId.Length >= 20 &&
        link.Contains("gangsloni", StringComparison.OrdinalIgnoreCase) &&
        link.Contains(".zip", StringComparison.OrdinalIgnoreCase);

    internal static bool TryExtractStorageKey(string link, out string storageKey)
    {
        storageKey = string.Empty;

        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri))
        {
            return false;
        }

        storageKey = uri.AbsolutePath.TrimStart('/');
        return !string.IsNullOrWhiteSpace(storageKey);
    }

    internal static DownloadLink ToDownloadLink(GMehPluginFile file, string url)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(file.Version))
        {
            parts.Add(file.Version.Trim());
        }

        if (!string.IsNullOrWhiteSpace(file.Name))
        {
            parts.Add(file.Name.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(file.Type))
        {
            parts.Add(file.Type.Trim());
        }

        if (file.Latest)
        {
            parts.Add("Latest");
        }

        var label = parts.Count == 0 ? "Download" : string.Join(" · ", parts);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return new DownloadLink(label, url);
        }

        return new DownloadLink(label, uri.AbsoluteUri, uri.Host);
    }

    private async Task<GMehSource.GMehPlugin?> FindPluginAsync(
        string catalogSlug,
        string pluginKey,
        CancellationToken cancellationToken)
    {
        var plugins = await GMehSource.FetchCatalogAsync(_http, catalogSlug, cancellationToken);
        return plugins.FirstOrDefault(plugin =>
            plugin.Key != null &&
            plugin.Key.Equals(pluginKey, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<GMehPluginFilesResponse> FetchPluginFilesAsync(
        string pluginId,
        Uri referer,
        CancellationToken cancellationToken)
    {
        var uri = new Uri(
            new Uri(GMehHttpHelper.SiteBaseUrl),
            $"api/library/plugin-files?pluginId={Uri.EscapeDataString(pluginId)}");
        var json = await GMehHttpHelper.GetStringAsync(_http, uri, referer, cancellationToken);
        return JsonSerializer.Deserialize<GMehPluginFilesResponse>(json, JsonOptions)
            ?? new GMehPluginFilesResponse();
    }

    private async Task<string?> ResolveDownloadUrlAsync(
        string fileId,
        string storageKey,
        Uri referer,
        CancellationToken cancellationToken)
    {
        var uri = new Uri(
            new Uri(GMehHttpHelper.ApiBaseUrl),
            $"getURL?key={Uri.EscapeDataString(storageKey)}&id={Uri.EscapeDataString(fileId)}");

        var json = await GMehHttpHelper.GetStringAsync(_http, uri, referer, cancellationToken);
        var response = JsonSerializer.Deserialize<GMehGetUrlResponse>(json, JsonOptions);
        return string.IsNullOrWhiteSpace(response?.Url) ? null : response.Url.Trim();
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }

    [GeneratedRegex(
        "\"id\":\"(?<id>[^\"]+)\".*?\"link\":\"(?<link>https://[^\"]+)\"",
        RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex DownloadLinkRegex();

    internal sealed class GMehPluginFile
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("name")]
        public string? Name { get; init; }

        [JsonPropertyName("version")]
        public string? Version { get; init; }

        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("latest")]
        public bool Latest { get; init; }
    }

    private sealed class GMehPluginFilesResponse
    {
        [JsonPropertyName("files")]
        public List<GMehPluginFile>? Files { get; init; }
    }

    private sealed class GMehGetUrlResponse
    {
        [JsonPropertyName("url")]
        public string? Url { get; init; }
    }
}
