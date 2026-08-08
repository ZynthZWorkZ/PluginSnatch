using System.Text.RegularExpressions;
using HtmlAgilityPack;
using PluginSnatch.Core;

namespace PluginSnatch.Sources.FourDownload;

public sealed partial class FourDownloadDownloadResolver : IDisposable
{
    private static readonly (string Key, string DisplayName)[] HostKeys =
    [
        ("cloud", "Mirror"),
        ("gdrive", "Google Drive"),
        ("mediafire", "MediaFire"),
        ("mega", "MEGA"),
        ("pixeldrain", "PixelDrain"),
        ("gofile", "GoFile"),
        ("onedrive", "OneDrive"),
        ("dropbox", "Dropbox"),
        ("usersdrive", "UsersDrive"),
        ("torrent", "Torrent"),
        ("rapidgator", "RapidGator"),
        ("box", "Box"),
        ("vikingfile", "VikingFile")
    ];

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public FourDownloadDownloadResolver(HttpClient? httpClient = null)
    {
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? CreateHttpClient();
    }

    public async Task<IReadOnlyList<DownloadLink>> GetDownloadLinksAsync(
        Uri postUrl,
        CancellationToken cancellationToken = default)
    {
        if (!IsFourDownloadPostUrl(postUrl))
        {
            throw new InvalidOperationException($"Not a 4download.net post URL: {postUrl}");
        }

        var html = await _http.GetStringAsync(postUrl, cancellationToken);
        return ParseDownloadLinks(html);
    }

    internal static bool IsFourDownloadPostUrl(Uri postUrl) =>
        postUrl.Host.Contains("4download.net", StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<DownloadLink> ParseDownloadLinks(string html)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);

        var anchors = document.DocumentNode.SelectNodes("//div[@id='page__dl']//a[@id='oke-link']")
            ?? document.DocumentNode.SelectNodes("//a[@id='oke-link']");

        if (anchors is null || anchors.Count == 0)
        {
            return ParseDownloadLinksFromRawHtml(html);
        }

        return CollectLinks(anchors);
    }

    internal static bool TryParseDownloadsHref(string href, out Dictionary<string, string> parameters)
    {
        parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var hashIndex = href.IndexOf('#');
        if (hashIndex < 0)
        {
            return false;
        }

        var fragment = LineBreakRegex().Replace(href[(hashIndex + 1)..], string.Empty);
        if (string.IsNullOrWhiteSpace(fragment))
        {
            return false;
        }

        foreach (var pair in fragment.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separatorIndex = pair.IndexOf('=');
            if (separatorIndex <= 0)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(pair[..separatorIndex]);
            var value = Uri.UnescapeDataString(pair[(separatorIndex + 1)..]);
            if (!string.IsNullOrWhiteSpace(value))
            {
                parameters[key] = value;
            }
        }

        return parameters.Count > 0;
    }

    internal static string ResolveCloudHostLabel(Uri uri)
    {
        var host = uri.Host;

        if (host.Contains("drive.google", StringComparison.OrdinalIgnoreCase))
        {
            return "Google Drive";
        }

        if (host.Contains("mediafire", StringComparison.OrdinalIgnoreCase))
        {
            return "MediaFire";
        }

        if (host.Contains("mega", StringComparison.OrdinalIgnoreCase))
        {
            return "MEGA";
        }

        if (host.Contains("pixeldrain", StringComparison.OrdinalIgnoreCase))
        {
            return "PixelDrain";
        }

        if (host.Contains("buzzheavier", StringComparison.OrdinalIgnoreCase))
        {
            return "BuzzHeavier";
        }

        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? host[4..]
            : host;
    }

    internal static string BuildLabel(string? fileName, string? size, string? password, string hostLabel)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            parts.Add(fileName.Trim());
        }

        parts.Add(hostLabel);

        if (!string.IsNullOrWhiteSpace(size))
        {
            parts.Add(size.Trim());
        }

        if (!string.IsNullOrWhiteSpace(password))
        {
            parts.Add($"Pass: {password.Trim()}");
        }

        return parts.Count == 0 ? "Download" : string.Join(" · ", parts);
    }

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient
        {
            BaseAddress = new Uri(FourDownloadSource.BaseUrl)
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        return http;
    }

    private static IReadOnlyList<DownloadLink> ParseDownloadLinksFromRawHtml(string html)
    {
        var results = new List<DownloadLink>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in DownloadsHrefRegex().Matches(html))
        {
            var href = match.Groups["href"].Value;
            if (!TryParseDownloadsHref(href, out var parameters))
            {
                continue;
            }

            AddLinksFromParameters(parameters, results, seenUrls);
        }

        return results;
    }

    private static IReadOnlyList<DownloadLink> CollectLinks(HtmlNodeCollection anchors)
    {
        var results = new List<DownloadLink>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var anchor in anchors)
        {
            var href = anchor.GetAttributeValue("href", string.Empty);
            if (string.IsNullOrWhiteSpace(href) ||
                !href.Contains("downloads.html", StringComparison.OrdinalIgnoreCase) ||
                !TryParseDownloadsHref(href, out var parameters))
            {
                continue;
            }

            AddLinksFromParameters(parameters, results, seenUrls);
        }

        return results;
    }

    private static void AddLinksFromParameters(
        IReadOnlyDictionary<string, string> parameters,
        List<DownloadLink> results,
        HashSet<string> seenUrls)
    {
        parameters.TryGetValue("name", out var fileName);
        parameters.TryGetValue("size", out var size);
        parameters.TryGetValue("password", out var password);

        foreach (var (key, displayName) in HostKeys)
        {
            if (!parameters.TryGetValue(key, out var url) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                continue;
            }

            var normalizedUrl = uri.AbsoluteUri;
            if (!seenUrls.Add(normalizedUrl))
            {
                continue;
            }

            var hostLabel = key.Equals("cloud", StringComparison.OrdinalIgnoreCase)
                ? ResolveCloudHostLabel(uri)
                : displayName;

            results.Add(new DownloadLink(
                BuildLabel(fileName, size, password, hostLabel),
                normalizedUrl,
                uri.Host));
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }

    [GeneratedRegex(@"[\r\n\t]+", RegexOptions.CultureInvariant)]
    private static partial Regex LineBreakRegex();

    [GeneratedRegex(
        @"href=""(?<href>[^""]*downloads\.html[^""]*)""[^>]*\sid=""oke-link""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex DownloadsHrefRegex();
}
