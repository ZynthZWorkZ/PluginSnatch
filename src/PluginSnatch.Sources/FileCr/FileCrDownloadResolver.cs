using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PluginSnatch.Core;

namespace PluginSnatch.Sources.FileCr;

public sealed partial class FileCrDownloadResolver : IDisposable
{
    private const string BaseUrl = "https://filecr.com/";
    private const string DownloadLinkPath = "api/actions/downloadlink/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] LinkTypeOrder = ["Torrent", "Instant", "Internal"];

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public FileCrDownloadResolver(HttpClient? httpClient = null)
    {
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? CreateHttpClient();

        if (!_http.DefaultRequestHeaders.UserAgent.Any())
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        }
    }

    public async Task<IReadOnlyList<DownloadLink>> GetDownloadLinksAsync(
        Uri postUrl,
        CancellationToken cancellationToken = default)
    {
        var (html, post) = await FetchPostAsync(postUrl, cancellationToken);

        var candidates = CollectLinkCandidates(post, html);
        if (candidates.Count == 0)
        {
            return [];
        }

        var results = new List<DownloadLink>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var resolved = await ResolveLinkIdAsync(candidate.LinkId, postUrl, cancellationToken);
            if (resolved is null)
            {
                continue;
            }

            var downloadLink = ToDownloadLink(candidate.Label, resolved);
            if (downloadLink is null || !seenUrls.Add(downloadLink.Url))
            {
                continue;
            }

            results.Add(downloadLink);
            await Task.Delay(120, cancellationToken);
        }

        return results;
    }

    internal static FileCrPostDetail? ExtractPostDetail(string html)
    {
        var json = ExtractNextDataJson(html);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        var root = JsonSerializer.Deserialize<FileCrPostNextDataRoot>(json, JsonOptions);
        return root?.Props?.PageProps?.Post;
    }

    internal static string? ExtractNextDataJson(string html) =>
        NextDataRegex().Match(html) is { Success: true } match ? match.Groups[1].Value : null;

    internal static IReadOnlyList<FileCrLinkCandidate> CollectLinkCandidates(
        FileCrPostDetail post,
        string? html = null)
    {
        if (post.Downloads is null || post.Downloads.Count == 0)
        {
            return [];
        }

        var visibleLinkIds = ParseVisibleLinkIds(html);
        var visibleLinkIdSet = visibleLinkIds.ToHashSet();
        var candidates = new List<FileCrLinkCandidate>();
        var seenLinkIds = new HashSet<int>();

        foreach (var download in post.Downloads)
        {
            if (download.Links is null || download.Links.Count == 0)
            {
                continue;
            }

            foreach (var normalizedType in LinkTypeOrder)
            {
                var link = PickLinkForType(download, normalizedType, visibleLinkIdSet);
                if (link is null || !seenLinkIds.Add(link.Id))
                {
                    continue;
                }

                candidates.Add(new FileCrLinkCandidate(
                    link.Id,
                    BuildLabel(download, link)));
            }
        }

        return candidates;
    }

    internal static IReadOnlyList<int> ParseVisibleLinkIds(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var ids = new List<int>();
        var seen = new HashSet<int>();

        foreach (Match match in HtmlTooltipLinkIdRegex().Matches(html))
        {
            if (!int.TryParse(match.Groups[1].Value, out var linkId) || !seen.Add(linkId))
            {
                continue;
            }

            ids.Add(linkId);
        }

        return ids;
    }

    internal static FileCrDownloadLink? PickLinkForType(
        FileCrDownloadEntry download,
        string normalizedType,
        IReadOnlySet<int> visibleLinkIds)
    {
        var links = download.Links?
            .Where(link => NormalizeLinkType(link.Type) == normalizedType)
            .ToList();

        if (links is null || links.Count == 0)
        {
            return null;
        }

        if (links.Count == 1)
        {
            return links[0];
        }

        var visibleMatches = links
            .Where(link => visibleLinkIds.Contains(link.Id))
            .OrderByDescending(link => link.Id)
            .ToList();

        if (visibleMatches.Count > 0)
        {
            return visibleMatches[0];
        }

        // FileCR often keeps stale duplicate mirrors in JSON; prefer the highest id.
        return links.OrderByDescending(link => link.Id).First();
    }

    internal static string NormalizeLinkType(string? type) =>
        type?.Trim() switch
        {
            "Instant" => "Instant",
            "Internal" => "Internal",
            "Torrent" => "Torrent",
            _ => type?.Trim() ?? string.Empty
        };

    internal static string BuildLabel(FileCrDownloadEntry download, FileCrDownloadLink link)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(download.Version))
        {
            parts.Add(download.Version.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(download.Filename))
        {
            parts.Add(download.Filename.Trim());
        }

        var typeLabel = FormatLinkType(link.Type);
        if (!string.IsNullOrWhiteSpace(typeLabel))
        {
            parts.Add(typeLabel);
        }

        var size = FormatSize(link.Size);
        if (!string.IsNullOrWhiteSpace(size))
        {
            parts.Add(size);
        }

        return parts.Count == 0 ? $"Link {link.Id}" : string.Join(" · ", parts);
    }

    internal static string? FormatLinkType(string? type) =>
        NormalizeLinkType(type) switch
        {
            "Instant" => "Fast Download",
            "Internal" => "Direct Download",
            "Torrent" => "Torrent",
            _ => string.IsNullOrWhiteSpace(type) ? null : type.Trim()
        };

    internal static string? FormatSize(FileCrDownloadSize? size)
    {
        if (size is null || string.IsNullOrWhiteSpace(size.Value))
        {
            return null;
        }

        var unit = string.IsNullOrWhiteSpace(size.Unit) ? string.Empty : $" {size.Unit}";
        return $"{size.Value.Trim()}{unit}";
    }

    internal static DownloadLink? ToDownloadLink(string label, string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
        {
            return new DownloadLink(label, url, "magnet");
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        if (uri.Host.Contains("filecr.com", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.Contains("file-download", StringComparison.OrdinalIgnoreCase))
        {
            return new DownloadLink($"{label} (FileCR page)", uri.AbsoluteUri, "filecr.com");
        }

        return new DownloadLink(label, uri.AbsoluteUri, uri.Host);
    }

    internal static string? ParseDownloadLinkUrl(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        body = body.Trim();
        if (body.Equals("success", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!body.StartsWith('{'))
        {
            return null;
        }

        var payload = JsonSerializer.Deserialize<FileCrDownloadLinkResponse>(body, JsonOptions);
        if (string.IsNullOrWhiteSpace(payload?.Url))
        {
            return null;
        }

        return payload.Url.Trim();
    }

    private async Task<string?> ResolveLinkIdAsync(
        int linkId,
        Uri postUrl,
        CancellationToken cancellationToken)
    {
        var url = await FetchDownloadLinkUrlAsync(linkId, postUrl, cancellationToken);
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (!IsFileCrInterstitial(url))
        {
            return url;
        }

        var interstitialUri = ToAbsoluteUri(url);
        await FileCrHttpHelper.GetStringAsync(_http, interstitialUri, cancellationToken, useFileCrSession: true);

        var resolvedUrl = await FetchDownloadLinkUrlAsync(linkId, interstitialUri, cancellationToken);
        return string.IsNullOrWhiteSpace(resolvedUrl) ? interstitialUri.AbsoluteUri : resolvedUrl;
    }

    private async Task<string?> FetchDownloadLinkUrlAsync(
        int linkId,
        Uri referer,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri(new Uri(BaseUrl), $"{DownloadLinkPath}?id={linkId}"));
        request.Headers.Referrer = referer;
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        FileCrHttpHelper.ApplySessionHeaders(request);

        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParseDownloadLinkUrl(body);
    }

    private static bool IsFileCrInterstitial(string url) =>
        url.Contains("filecr.com", StringComparison.OrdinalIgnoreCase) &&
        url.Contains("file-download", StringComparison.OrdinalIgnoreCase);

    private static Uri ToAbsoluteUri(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute))
        {
            return absolute;
        }

        return new Uri(new Uri(BaseUrl), url.TrimStart('/'));
    }

    private async Task<(string? Html, FileCrPostDetail Post)> FetchPostAsync(
        Uri postUrl,
        CancellationToken cancellationToken)
    {
        string? html = null;

        try
        {
            html = await FileCrHttpHelper.GetStringAsync(
                _http,
                postUrl,
                cancellationToken,
                useFileCrSession: true);
        }
        catch (HttpRequestException)
        {
            // Private FileCR posts return 404 without the assistant session cookies.
        }

        var post = html is not null ? ExtractPostDetail(html) : null;
        if (post is not null)
        {
            return (html, post);
        }

        var json = await FetchPostJsonAsync(postUrl, cancellationToken);
        post = ExtractPostDetailFromJson(json)
            ?? throw new InvalidOperationException("Could not find FileCR post data for this URL.");

        return (html, post);
    }

    private async Task<string> FetchPostJsonAsync(Uri postUrl, CancellationToken cancellationToken)
    {
        if (!TryParsePostPath(postUrl, out var categorySlug, out var postSlug))
        {
            throw new InvalidOperationException($"Could not parse FileCR post URL: {postUrl}");
        }

        var buildId = await GetBuildIdAsync(cancellationToken);
        var jsonUri = new Uri(
            new Uri(BaseUrl),
            $"_next/data/{buildId}/{categorySlug}/{postSlug}.json?categorySlug={categorySlug}&postSlug={postSlug}");

        return await FileCrHttpHelper.GetStringAsync(
            _http,
            jsonUri,
            cancellationToken,
            useFileCrSession: true);
    }

    private async Task<string> GetBuildIdAsync(CancellationToken cancellationToken)
    {
        var homeHtml = await FileCrHttpHelper.GetStringAsync(
            _http,
            new Uri(BaseUrl),
            cancellationToken,
            useFileCrSession: true);

        var match = BuildIdRegex().Match(homeHtml);
        if (!match.Success)
        {
            throw new InvalidOperationException("Could not determine FileCR build id.");
        }

        return match.Groups[1].Value;
    }

    internal static bool TryParsePostPath(Uri postUrl, out string categorySlug, out string postSlug)
    {
        categorySlug = string.Empty;
        postSlug = string.Empty;

        if (!postUrl.Host.Contains("filecr.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = postUrl.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (segments.Length < 2)
        {
            return false;
        }

        categorySlug = segments[0];
        postSlug = segments[1];
        return !string.IsNullOrWhiteSpace(categorySlug) && !string.IsNullOrWhiteSpace(postSlug);
    }

    internal static FileCrPostDetail? ExtractPostDetailFromJson(string json)
    {
        var direct = JsonSerializer.Deserialize<FileCrPostJsonRoot>(json, JsonOptions);
        if (direct?.PageProps?.Post is not null)
        {
            return direct.PageProps.Post;
        }

        return JsonSerializer.Deserialize<FileCrPostNextDataRoot>(json, JsonOptions)?
            .Props?
            .PageProps?
            .Post;
    }

    private static HttpClient CreateHttpClient()
    {
        var baseUri = new Uri(BaseUrl);
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            CookieContainer = new CookieContainer()
        };

        FileCrSession.ApplyToCookieContainer(handler.CookieContainer, baseUri);

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(60),
            BaseAddress = baseUri
        };
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }

    [GeneratedRegex(
        "<script id=\"__NEXT_DATA__\" type=\"application/json\">(.+?)</script>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex NextDataRegex();

    [GeneratedRegex(
        "data-tooltip-id=\"(?:Instant|Torrent|Internal)-(\\d+)\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTooltipLinkIdRegex();

    [GeneratedRegex(
        "/_next/static/([A-Za-z0-9_-]+)/",
        RegexOptions.CultureInvariant)]
    private static partial Regex BuildIdRegex();

    internal sealed record FileCrLinkCandidate(int LinkId, string Label);

    private sealed class FileCrPostJsonRoot
    {
        [JsonPropertyName("pageProps")]
        public FileCrPostPageProps? PageProps { get; init; }
    }

    private sealed class FileCrPostNextDataRoot
    {
        [JsonPropertyName("props")]
        public FileCrPostNextDataProps? Props { get; init; }
    }

    private sealed class FileCrPostNextDataProps
    {
        [JsonPropertyName("pageProps")]
        public FileCrPostPageProps? PageProps { get; init; }
    }

    internal sealed class FileCrPostPageProps
    {
        [JsonPropertyName("post")]
        public FileCrPostDetail? Post { get; init; }
    }

    internal sealed class FileCrPostDetail
    {
        [JsonPropertyName("downloads")]
        public List<FileCrDownloadEntry>? Downloads { get; init; }
    }

    internal sealed class FileCrDownloadEntry
    {
        [JsonPropertyName("filename")]
        public string? Filename { get; init; }

        [JsonPropertyName("version")]
        public string? Version { get; init; }

        [JsonPropertyName("releaseDate")]
        public string? ReleaseDate { get; init; }

        [JsonPropertyName("links")]
        public List<FileCrDownloadLink>? Links { get; init; }
    }

    internal sealed class FileCrDownloadLink
    {
        [JsonPropertyName("id")]
        public int Id { get; init; }

        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("size")]
        public FileCrDownloadSize? Size { get; init; }
    }

    internal sealed class FileCrDownloadSize
    {
        [JsonPropertyName("value")]
        public string? Value { get; init; }

        [JsonPropertyName("unit")]
        public string? Unit { get; init; }
    }

    private sealed class FileCrDownloadLinkResponse
    {
        [JsonPropertyName("success")]
        public bool Success { get; init; }

        [JsonPropertyName("url")]
        public string? Url { get; init; }
    }
}
