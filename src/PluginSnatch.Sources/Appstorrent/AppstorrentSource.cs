using System.Text.RegularExpressions;
using HtmlAgilityPack;
using PluginSnatch.Core;

namespace PluginSnatch.Sources.Appstorrent;

public sealed partial class AppstorrentSource : ISearchSource
{
    private const string BaseUrl = "https://appstorrent.ru/";

    private static readonly Regex PostPathRegex = new(
        @"^/(?:\d+|[\w-]+/\d+)[^/?#]*\.html",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IPageContentProvider _pages;

    public AppstorrentSource(IPageContentProvider pages)
    {
        _pages = pages;
    }

    public string Id => "appstorrent";

    public string DisplayName => "Appstorrent.ru";

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var searchUri = BuildSearchUri(query);
        var html = await _pages.GetHtmlAsync(searchUri, PageFetchOptions.English, cancellationToken);

        if (IsCloudflareChallenge(html))
        {
            throw new InvalidOperationException(
                "Cloudflare challenge detected. Open Appstorrent in the browser and complete verification first.");
        }

        return ParseResults(html, searchUri);
    }

    internal static Uri BuildSearchUri(string query)
    {
        var encoded = Uri.EscapeDataString(query.Trim());
        return new Uri($"{BaseUrl}?story={encoded}&do=search&subaction=search");
    }

    internal static bool IsCloudflareChallenge(string html) =>
        html.Contains("Just a moment", StringComparison.OrdinalIgnoreCase) ||
        html.Contains("cf-challenge", StringComparison.OrdinalIgnoreCase) ||
        html.Contains("challenge-platform", StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<SearchResult> ParseResults(string html, Uri pageUri)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);

        var baseUri = new Uri(pageUri.GetLeftPart(UriPartial.Authority));
        var contentRoot = document.DocumentNode.SelectSingleNode("//div[@id='dle-content']")
            ?? document.DocumentNode.SelectSingleNode("//main")
            ?? document.DocumentNode;

        var results = new List<SearchResult>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var block in FindResultBlocks(contentRoot))
        {
            var link = block.SelectSingleNode(".//a[@href]")
                ?? block.SelectSingleNode("ancestor-or-self::a[@href]");
            if (link is null)
            {
                continue;
            }

            var href = link.GetAttributeValue("href", string.Empty).Trim();
            if (!TryResolvePostUrl(href, baseUri, out var absoluteUrl))
            {
                continue;
            }

            if (!seenUrls.Add(absoluteUrl))
            {
                continue;
            }

            var title = ExtractTitle(link);
            if (string.IsNullOrWhiteSpace(title) || title.Length < 2 || IsIgnoredTitle(title))
            {
                continue;
            }

            var imageUrl = ExtractImageUrl(block, baseUri);

            results.Add(new SearchResult(
                SourceId: "appstorrent",
                Title: title,
                Url: absoluteUrl,
                ImageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
                Platform: "mac"));
        }

        if (results.Count > 0)
        {
            return results;
        }

        return ParseResultsFromLinks(contentRoot, baseUri);
    }

    private static IEnumerable<HtmlNode> FindResultBlocks(HtmlNode contentRoot)
    {
        var blocks = contentRoot.SelectNodes(
            ".//*[self::article or self::div or self::li][" +
            "contains(@class,'short') or contains(@class,'story') or " +
            "contains(@class,'item') or contains(@class,'card') or contains(@class,'post')]");
        if (blocks is not null)
        {
            foreach (var block in blocks)
            {
                yield return block;
            }

            yield break;
        }

        var linkNodes = contentRoot.SelectNodes(".//a[@href]");
        if (linkNodes is null)
        {
            yield break;
        }

        foreach (var link in linkNodes)
        {
            var href = link.GetAttributeValue("href", string.Empty).Trim();
            if (href.Length == 0)
            {
                continue;
            }

            yield return link;
        }
    }

    private static IReadOnlyList<SearchResult> ParseResultsFromLinks(HtmlNode contentRoot, Uri baseUri)
    {
        var results = new List<SearchResult>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var linkNodes = contentRoot.SelectNodes(".//a[@href]");
        if (linkNodes is null)
        {
            return results;
        }

        foreach (var link in linkNodes)
        {
            var href = link.GetAttributeValue("href", string.Empty).Trim();
            if (!TryResolvePostUrl(href, baseUri, out var absoluteUrl))
            {
                continue;
            }

            if (!seenUrls.Add(absoluteUrl))
            {
                continue;
            }

            var title = ExtractTitle(link);
            if (string.IsNullOrWhiteSpace(title) || title.Length < 2 || IsIgnoredTitle(title))
            {
                continue;
            }

            var imageUrl = ExtractImageUrl(link, baseUri);

            results.Add(new SearchResult(
                SourceId: "appstorrent",
                Title: title,
                Url: absoluteUrl,
                ImageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
                Platform: "mac"));
        }

        return results;
    }

    private static string? ExtractImageUrl(HtmlNode scope, Uri baseUri)
    {
        var imageNode = scope.SelectSingleNode(".//img");
        if (imageNode is not null)
        {
            var fromImg = ResolveImageAttribute(imageNode);
            if (fromImg is not null)
            {
                return MakeAbsolute(baseUri, fromImg);
            }
        }

        var styledNode = scope.SelectSingleNode(".//*[@style]");
        if (styledNode is not null)
        {
            var style = styledNode.GetAttributeValue("style", string.Empty);
            var match = BackgroundImageRegex().Match(style);
            if (match.Success)
            {
                return MakeAbsolute(baseUri, match.Groups[1].Value);
            }
        }

        return null;
    }

    private static string? ResolveImageAttribute(HtmlNode imageNode)
    {
        var raw = FirstNonEmpty(
            imageNode.GetAttributeValue("src", string.Empty),
            imageNode.GetAttributeValue("data-src", string.Empty),
            imageNode.GetAttributeValue("data-lazy-src", string.Empty),
            imageNode.GetAttributeValue("data-original", string.Empty),
            imageNode.GetAttributeValue("data-lazy", string.Empty));

        if (!string.IsNullOrWhiteSpace(raw))
        {
            return raw.Trim();
        }

        var srcSet = imageNode.GetAttributeValue("srcset", string.Empty);
        if (string.IsNullOrWhiteSpace(srcSet))
        {
            return null;
        }

        var first = srcSet.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => part.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0])
            .FirstOrDefault(part => !string.IsNullOrWhiteSpace(part));

        return string.IsNullOrWhiteSpace(first) ? null : first.Trim();
    }

    private static string? MakeAbsolute(Uri baseUri, string imageUrl)
    {
        if (string.IsNullOrWhiteSpace(imageUrl) ||
            imageUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return Uri.TryCreate(baseUri, imageUrl, out var absolute)
            ? absolute.AbsoluteUri
            : imageUrl;
    }

    private static string FirstNonEmpty(params string[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return string.Empty;
    }

    private static bool TryResolvePostUrl(string href, Uri baseUri, out string absoluteUrl)
    {
        absoluteUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(href) ||
            href.StartsWith('#') ||
            href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!Uri.TryCreate(baseUri, href, out var uri))
        {
            return false;
        }

        if (!uri.Host.Contains("appstorrent.ru", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var path = uri.AbsolutePath;
        if (!PostPathRegex.IsMatch(path))
        {
            return false;
        }

        absoluteUrl = uri.GetLeftPart(UriPartial.Path);
        return true;
    }

    private static string ExtractTitle(HtmlNode link)
    {
        var fromNode = HtmlEntity.DeEntitize(link.InnerText.Trim());
        if (!string.IsNullOrWhiteSpace(fromNode) && fromNode.Length > 2)
        {
            return CollapseWhitespace(fromNode);
        }

        var fromTitle = link.GetAttributeValue("title", string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(fromTitle))
        {
            return HtmlEntity.DeEntitize(fromTitle);
        }

        var imageAlt = link.SelectSingleNode(".//img")?.GetAttributeValue("alt", string.Empty).Trim();
        return string.IsNullOrWhiteSpace(imageAlt) ? string.Empty : HtmlEntity.DeEntitize(imageAlt);
    }

    private static bool IsIgnoredTitle(string title) =>
        title.Equals("Advanced search", StringComparison.OrdinalIgnoreCase) ||
        title.Equals("Search", StringComparison.OrdinalIgnoreCase) ||
        title.Contains("Войти", StringComparison.Ordinal) ||
        title.Contains("Login", StringComparison.OrdinalIgnoreCase);

    private static string CollapseWhitespace(string value) =>
        WhitespaceRegex().Replace(value, " ").Trim();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"background-image\s*:\s*url\(['""]?([^'""\)]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BackgroundImageRegex();
}
