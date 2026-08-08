using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using PluginSnatch.Core;

namespace PluginSnatch.Sources.Appstorrent;

public sealed partial class AppstorrentDownloadResolver
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IPageContentProvider _pages;

    public AppstorrentDownloadResolver(IPageContentProvider pages)
    {
        _pages = pages;
    }

    public async Task<IReadOnlyList<DownloadLink>> GetDownloadLinksAsync(
        Uri postUrl,
        CancellationToken cancellationToken = default)
    {
        var html = await _pages.GetHtmlAsync(postUrl, PageFetchOptions.Default, cancellationToken);

        if (AppstorrentSource.IsCloudflareChallenge(html))
        {
            throw new InvalidOperationException(
                "Cloudflare challenge detected. Open Appstorrent in the browser and complete verification first.");
        }

        var links = ParsePostPageHtml(html, postUrl);
        if (links.Count > 0)
        {
            return links;
        }

        var scriptResult = await _pages.ExecuteScriptOnPageAsync(
            postUrl,
            ExtractionScript,
            PageFetchOptions.Default,
            cancellationToken);

        return ParseScriptResult(scriptResult, postUrl);
    }

    internal static IReadOnlyList<DownloadLink> ParsePostPageHtml(string html, Uri pageUri)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);

        var groupButton = document.DocumentNode.SelectSingleNode("//div[@id='GroupButton']");
        if (groupButton is not null)
        {
            var links = ParseDownloadScope(groupButton, pageUri);
            if (links.Count > 0)
            {
                return links;
            }
        }

        var listLink = document.DocumentNode.SelectSingleNode("//div[contains(@class,'list_link')]");
        if (listLink is not null)
        {
            return ParseDownloadScope(listLink.ParentNode ?? listLink, pageUri);
        }

        return [];
    }

    internal static IReadOnlyList<DownloadLink> ParseScriptResult(string scriptResult, Uri? pageUri = null)
    {
        try
        {
            var payload = UnwrapJsonString(scriptResult.Trim());
            if (string.IsNullOrWhiteSpace(payload))
            {
                return [];
            }

            if (payload.StartsWith('['))
            {
                return ParseLinkEntries(JsonSerializer.Deserialize<List<ScriptLinkEntry>>(payload, JsonOptions));
            }

            var envelope = JsonSerializer.Deserialize<ScriptResultEnvelope>(payload, JsonOptions);
            if (envelope?.Links is { Count: > 0 })
            {
                return ParseLinkEntries(envelope.Links);
            }

            if (!string.IsNullOrWhiteSpace(envelope?.Html))
            {
                return ParseGroupButtonHtml(envelope.Html, pageUri ?? new Uri("https://appstorrent.ru/"));
            }

            return [];
        }
        catch
        {
            return [];
        }
    }

    internal static IReadOnlyList<DownloadLink> ParseGroupButtonHtml(string html, Uri pageUri)
    {
        var document = new HtmlDocument();
        document.LoadHtml($"<div id=\"GroupButton\">{html}</div>");
        var groupButton = document.DocumentNode.SelectSingleNode("//div[@id='GroupButton']");
        return groupButton is null ? [] : ParseDownloadScope(groupButton, pageUri);
    }

    private static IReadOnlyList<DownloadLink> ParseDownloadScope(HtmlNode scope, Uri pageUri)
    {
        var links = new List<DownloadLink>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var containers = scope.SelectNodes(
            ".//div[contains(@class,'list_link') or contains(@class,'more-vers')]");
        if (containers is not null)
        {
            foreach (var container in containers)
            {
                CollectFromContainer(container, pageUri, links, seen);
            }
        }

        if (links.Count == 0)
        {
            CollectFromContainer(scope, pageUri, links, seen);
        }

        return links;
    }

    private static void CollectFromContainer(
        HtmlNode container,
        Uri pageUri,
        List<DownloadLink> links,
        HashSet<string> seen)
    {
        var spoilers = container.SelectNodes(".//div[contains(@class,'text_spoiler')]");
        if (spoilers is not null)
        {
            foreach (var spoiler in spoilers)
            {
                var version = ExtractSpoilerTitle(spoiler);
                CollectAnchors(spoiler, version, pageUri, links, seen);
            }
        }

        CollectDirectAnchors(container, pageUri, links, seen);
    }

    private static void CollectDirectAnchors(
        HtmlNode container,
        Uri pageUri,
        List<DownloadLink> links,
        HashSet<string> seen)
    {
        var anchors = container.SelectNodes(
            ".//a[@href][not(ancestor::div[contains(@class,'text_spoiler')])][not(ancestor::div[contains(@class,'info')])]");
        if (anchors is null)
        {
            return;
        }

        foreach (var anchor in anchors)
        {
            CollectAnchor(anchor, version: null, pageUri, links, seen);
        }
    }

    private static IReadOnlyList<DownloadLink> ParseLinkEntries(List<ScriptLinkEntry>? entries)
    {
        if (entries is null || entries.Count == 0)
        {
            return [];
        }

        return entries
            .Select(entry => ToDownloadLink(BuildLabel(entry), entry.Url))
            .Where(link => link is not null)
            .Cast<DownloadLink>()
            .DistinctBy(link => link.Url, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string BuildLabel(ScriptLinkEntry entry)
    {
        var label = LocalizeDownloadLabel(CollapseWhitespace(entry.Label ?? string.Empty));
        var version = CollapseWhitespace(entry.Version ?? string.Empty);

        if (!string.IsNullOrWhiteSpace(version) &&
            !string.IsNullOrWhiteSpace(label) &&
            !label.Contains(version, StringComparison.OrdinalIgnoreCase))
        {
            return $"{version} — {label}";
        }

        return string.IsNullOrWhiteSpace(label) ? version : label;
    }

    private static void CollectAnchors(
        HtmlNode scope,
        string? version,
        Uri pageUri,
        List<DownloadLink> links,
        HashSet<string> seen)
    {
        var anchors = scope.SelectNodes(".//a[@href]");
        if (anchors is null)
        {
            return;
        }

        foreach (var anchor in anchors)
        {
            CollectAnchor(anchor, version, pageUri, links, seen);
        }
    }

    private static void CollectAnchor(
        HtmlNode anchor,
        string? version,
        Uri pageUri,
        List<DownloadLink> links,
        HashSet<string> seen)
    {
        var baseUri = new Uri(pageUri.GetLeftPart(UriPartial.Authority));
        var href = anchor.GetAttributeValue("href", string.Empty).Trim();
        if (!TryNormalizeUrl(href, baseUri, out var absoluteUrl))
        {
            return;
        }

        if (!seen.Add(absoluteUrl))
        {
            return;
        }

        var label = CollapseWhitespace(HtmlEntity.DeEntitize(anchor.InnerText));
        if (IsNoiseLabel(label))
        {
            return;
        }

        label = LocalizeDownloadLabel(label);

        if (!string.IsNullOrWhiteSpace(version) &&
            !string.IsNullOrWhiteSpace(label) &&
            !label.Contains(version, StringComparison.OrdinalIgnoreCase))
        {
            label = $"{version} — {label}";
        }

        links.Add(new DownloadLink(
            string.IsNullOrWhiteSpace(label) ? GetHost(absoluteUrl) : label,
            absoluteUrl,
            GetHost(absoluteUrl)));
    }

    internal static string LocalizeDownloadLabel(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return label;
        }

        if (label.Contains("mediafire", StringComparison.OrdinalIgnoreCase))
        {
            return "Download from MediaFire";
        }

        if (label.Contains("прямая ссылка", StringComparison.OrdinalIgnoreCase) ||
            label.Contains("direct link", StringComparison.OrdinalIgnoreCase))
        {
            return "Direct link (VK)";
        }

        if (label.Contains("mega.nz", StringComparison.OrdinalIgnoreCase) ||
            label.Contains("mega", StringComparison.OrdinalIgnoreCase))
        {
            return "Download from MEGA";
        }

        if (label.Contains("google drive", StringComparison.OrdinalIgnoreCase) ||
            label.Contains("drive.google", StringComparison.OrdinalIgnoreCase))
        {
            return "Download from Google Drive";
        }

        return label;
    }

    private static string? ExtractSpoilerTitle(HtmlNode spoiler)
    {
        var previous = spoiler.PreviousSibling;
        while (previous is not null && previous.NodeType != HtmlNodeType.Element)
        {
            previous = previous.PreviousSibling;
        }

        if (previous is null ||
            !previous.GetAttributeValue("class", string.Empty)
                .Contains("title_spoiler", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var title = CollapseWhitespace(HtmlEntity.DeEntitize(previous.InnerText));
        return string.IsNullOrWhiteSpace(title) ? null : title;
    }

    private static DownloadLink? ToDownloadLink(string? label, string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        var cleanLabel = CollapseWhitespace(label ?? string.Empty);
        if (IsNoiseLabel(cleanLabel))
        {
            cleanLabel = string.Empty;
        }

        var absoluteUrl = uri.AbsoluteUri;
        return new DownloadLink(
            string.IsNullOrWhiteSpace(cleanLabel) ? GetHost(absoluteUrl) : cleanLabel,
            absoluteUrl,
            GetHost(absoluteUrl));
    }

    private static bool TryNormalizeUrl(string href, Uri baseUri, out string absoluteUrl)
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

        if (uri.Scheme is not ("http" or "https"))
        {
            return false;
        }

        if (uri.Host.Contains("appstorrent.ru", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        absoluteUrl = uri.AbsoluteUri;
        return true;
    }

    private static bool IsNoiseLabel(string label) =>
        string.IsNullOrWhiteSpace(label) ||
        label.Equals("Close", StringComparison.OrdinalIgnoreCase) ||
        (label.Contains("скачать бесплатно", StringComparison.OrdinalIgnoreCase) && label.Length < 40);

    private static string GetHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;

    private static string CollapseWhitespace(string value) =>
        WhitespaceRegex().Replace(value, " ").Trim();

    private static string UnwrapJsonString(string payload)
    {
        if (!payload.StartsWith('"'))
        {
            return payload;
        }

        return JsonSerializer.Deserialize<string>(payload) ?? payload;
    }

    private sealed record ScriptLinkEntry(string? Label, string? Url, string? Version);

    private sealed record ScriptResultEnvelope(List<ScriptLinkEntry>? Links, string? Html);

    /// <summary>
    /// Fallback when links are not present in the initial HTML response.
    /// </summary>
    private const string ExtractionScript = """
        (function () {
          function clean(text) {
            return (text || '').replace(/\s+/g, ' ').trim();
          }

          function getSpoilerTitle(spoiler) {
            var node = spoiler.previousElementSibling;
            while (node && !node.classList.contains('title_spoiler')) {
              node = node.previousElementSibling;
            }
            return node ? clean(node.innerText || node.textContent) : '';
          }

          function collectFromDialog(dialog) {
            var seen = new Set();
            var links = [];

            dialog.querySelectorAll('.list_link .text_spoiler, .more-vers .text_spoiler').forEach(function (spoiler) {
              var version = getSpoilerTitle(spoiler);
              spoiler.querySelectorAll('a[href]').forEach(function (anchor) {
                addLink(anchor, version, seen, links);
              });
            });

            dialog.querySelectorAll('.list_link a[href], .more-vers a[href]').forEach(function (anchor) {
              if (anchor.closest('.text_spoiler') || anchor.closest('.info')) {
                return;
              }
              addLink(anchor, '', seen, links);
            });

            return links;
          }

          function addLink(anchor, version, seen, links) {
            var href = anchor.href || '';
            if (!href ||
                href.startsWith('javascript:') ||
                href.includes('appstorrent.ru') ||
                seen.has(href)) {
              return;
            }

            seen.add(href);
            var label = clean(anchor.innerText || anchor.textContent);
            links.push({ label: label || href, url: href, version: version });
          }

          function readDialog() {
            var dialog = document.getElementById('GroupButton');
            if (!dialog) {
              return [];
            }

            var links = collectFromDialog(dialog);
            if (links.length > 0) {
              return links;
            }

            try {
              if (typeof showGroupButton === 'function') {
                showGroupButton();
              }
            } catch (e) {}

            var trigger = document.querySelector('.btn-block a[onclick*="showGroupButton"], .btn-block button.big.green, .btn-block a');
            if (trigger) {
              trigger.click();
            }

            dialog = document.getElementById('GroupButton');
            return dialog ? collectFromDialog(dialog) : [];
          }

          return new Promise(function (resolve) {
            var attempts = 0;
            var timer = setInterval(function () {
              attempts++;
              var links = readDialog();
              var dialog = document.getElementById('GroupButton');

              if (links.length > 0 || attempts >= 8) {
                clearInterval(timer);
                resolve(JSON.stringify({
                  links: links,
                  html: dialog ? dialog.innerHTML : ''
                }));
              }
            }, 300);
          });
        })();
        """;

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();
}
