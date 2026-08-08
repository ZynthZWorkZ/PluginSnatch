using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using PluginSnatch.Core;

namespace PluginSnatch.Sources.FourDownload;

public sealed partial class FourDownloadSource : ISearchSource, IDisposable
{
    internal const string BaseUrl = "https://4download.net/";
    private const string SearchPath = "index.php?controller=ajax&mod=search";
    private const string DefaultSkin = "4downloadtools";

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public FourDownloadSource(HttpClient? httpClient = null)
    {
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? new HttpClient();
        if (_http.BaseAddress is null)
        {
            _http.BaseAddress = new Uri(BaseUrl);
        }

        if (!_http.DefaultRequestHeaders.UserAgent.Any())
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        }
    }

    public string Id => "4download";

    public string DisplayName => "4download.net";

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var homeHtml = await _http.GetStringAsync(BaseUrl, cancellationToken);
        var loginHash = ExtractLoginHash(homeHtml)
            ?? throw new InvalidOperationException("Could not find dle_login_hash on 4download.net homepage.");
        var skin = ExtractSkin(homeHtml) ?? DefaultSkin;

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["query"] = query.Trim(),
            ["skin"] = skin,
            ["user_hash"] = loginHash
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(BaseUrl), SearchPath))
        {
            Content = content
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");

        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var html = await response.Content.ReadAsStringAsync(cancellationToken);
        if (html.Contains("session has expired", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("4download.net session expired while searching.");
        }

        return ParseResults(html);
    }

    internal static string? ExtractLoginHash(string homeHtml) =>
        LoginHashRegex().Match(homeHtml) is { Success: true } match ? match.Groups[1].Value : null;

    internal static string? ExtractSkin(string homeHtml) =>
        SkinRegex().Match(homeHtml) is { Success: true } match ? match.Groups[1].Value : null;

    internal static IReadOnlyList<SearchResult> ParseResults(string html)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);

        var results = new List<SearchResult>();
        var nodes = document.DocumentNode.SelectNodes("//a[contains(@class,'fs-result')]");
        if (nodes is null)
        {
            return results;
        }

        foreach (var link in nodes)
        {
            var href = link.GetAttributeValue("href", string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(href))
            {
                continue;
            }

            var titleNode = link.SelectSingleNode(".//*[contains(@class,'fs-result__title')]");
            var title = HtmlEntity.DeEntitize(titleNode?.InnerText.Trim() ?? string.Empty);
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var imageNode = link.SelectSingleNode(".//img");
            var imageUrl = imageNode?.GetAttributeValue("src", string.Empty);

            results.Add(new SearchResult(
                SourceId: "4download",
                Title: title,
                Url: href,
                ImageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
                Platform: ResolvePlatformFromTitle(title)));
        }

        return results;
    }

    internal static string? ResolvePlatformFromTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var hasWindows = WindowsTitleRegex().IsMatch(title);
        var hasMac = MacTitleRegex().IsMatch(title);

        if (hasWindows && !hasMac)
        {
            return "windows";
        }

        if (hasMac && !hasWindows)
        {
            return "mac";
        }

        return null;
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }

    [GeneratedRegex(@"dle_login_hash\s*=\s*'([^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex LoginHashRegex();

    [GeneratedRegex(@"dle_skin\s*=\s*'([^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex SkinRegex();

    [GeneratedRegex(@"\b(?:for\s+)?windows\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WindowsTitleRegex();

    [GeneratedRegex(@"\b(?:for\s+)?(?:mac(?:\s*os)?|osx|os\s*x)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex MacTitleRegex();
}
