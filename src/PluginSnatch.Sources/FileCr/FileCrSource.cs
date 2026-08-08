using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PluginSnatch.Core;

namespace PluginSnatch.Sources.FileCr;

public sealed partial class FileCrSource : ISearchSource, IDisposable
{
    private const string BaseUrl = "https://filecr.com/";

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public FileCrSource(HttpClient? httpClient = null)
    {
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60)
        };

        if (!_http.DefaultRequestHeaders.UserAgent.Any())
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        }
    }

    public string Id => "filecr";

    public string DisplayName => "FileCR";

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var results = new List<SearchResult>();
        var page = 1;
        var lastPage = 1;

        do
        {
            string html;
            try
            {
                html = await FileCrHttpHelper.GetStringAsync(
                    _http,
                    BuildSearchUri(query, page),
                    cancellationToken);
            }
            catch when (results.Count > 0)
            {
                break;
            }

            var pageProps = ExtractPageProps(html)
                ?? throw new InvalidOperationException("Could not find FileCR search data in page HTML.");

            lastPage = pageProps.Meta?.LastPage ?? 1;
            results.AddRange(ParsePosts(pageProps.Posts));

            page++;

            if (page <= lastPage)
            {
                await Task.Delay(150, cancellationToken);
            }
        }
        while (page <= lastPage);

        return results;
    }

    internal static Uri BuildSearchUri(string query, int page = 1)
    {
        var encoded = Uri.EscapeDataString(query.Trim());
        var path = page <= 1
            ? $"search/?q={encoded}"
            : $"search/?q={encoded}&page={page}";
        return new Uri(new Uri(BaseUrl), path);
    }

    internal static FileCrPageProps? ExtractPageProps(string html)
    {
        var match = NextDataRegex().Match(html);
        if (!match.Success)
        {
            return null;
        }

        var root = JsonSerializer.Deserialize<FileCrNextDataRoot>(match.Groups[1].Value, JsonOptions);
        return root?.Props?.PageProps;
    }

    internal static IReadOnlyList<SearchResult> ParsePosts(IReadOnlyList<FileCrPost>? posts)
    {
        if (posts is null || posts.Count == 0)
        {
            return [];
        }

        var results = new List<SearchResult>(posts.Count);
        foreach (var post in posts)
        {
            if (string.IsNullOrWhiteSpace(post.Title) || string.IsNullOrWhiteSpace(post.Slug))
            {
                continue;
            }

            var categorySlug = post.Categories?.Primary?.SlugPermanent;
            if (string.IsNullOrWhiteSpace(categorySlug))
            {
                continue;
            }

            var url = $"{BaseUrl}{categorySlug.Trim('/')}/{post.Slug.Trim('/')}/";

            results.Add(new SearchResult(
                SourceId: "filecr",
                Title: post.Title.Trim(),
                Url: url,
                Description: string.IsNullOrWhiteSpace(post.Excerpt) ? null : post.Excerpt.Trim(),
                ImageUrl: string.IsNullOrWhiteSpace(post.Icon) ? null : post.Icon.Trim(),
                Platform: ResolvePlatform(post.Categories?.Primary)));
        }

        return results;
    }

    internal static string? ResolvePlatform(FileCrCategory? category)
    {
        if (category is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(category.Name))
        {
            return NormalizePlatformKey(category.Name);
        }

        if (string.IsNullOrWhiteSpace(category.SlugPermanent))
        {
            return null;
        }

        var slug = category.SlugPermanent.Trim().Trim('/');
        var firstSegment = slug.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(firstSegment) ? null : NormalizePlatformKey(firstSegment);
    }

    internal static string NormalizePlatformKey(string value)
    {
        var key = value.Trim().ToLowerInvariant();
        return key switch
        {
            "mac os" or "macos" or "mac-os" or "osx" or "os x" => "mac",
            "win" => "windows",
            _ => key.Split(['-', ' ', '_'], StringSplitOptions.RemoveEmptyEntries)[0]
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

    private sealed class FileCrNextDataRoot
    {
        [JsonPropertyName("props")]
        public FileCrNextDataProps? Props { get; init; }
    }

    private sealed class FileCrNextDataProps
    {
        [JsonPropertyName("pageProps")]
        public FileCrPageProps? PageProps { get; init; }
    }

    internal sealed class FileCrPageProps
    {
        [JsonPropertyName("posts")]
        public List<FileCrPost>? Posts { get; init; }

        [JsonPropertyName("meta")]
        public FileCrMeta? Meta { get; init; }
    }

    internal sealed class FileCrPost
    {
        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("slug")]
        public string? Slug { get; init; }

        [JsonPropertyName("excerpt")]
        public string? Excerpt { get; init; }

        [JsonPropertyName("icon")]
        public string? Icon { get; init; }

        [JsonPropertyName("categories")]
        public FileCrCategories? Categories { get; init; }
    }

    internal sealed class FileCrCategories
    {
        [JsonPropertyName("primary")]
        public FileCrCategory? Primary { get; init; }
    }

    internal sealed class FileCrCategory
    {
        [JsonPropertyName("slug_permanent")]
        public string? SlugPermanent { get; init; }

        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    internal sealed class FileCrMeta
    {
        [JsonPropertyName("last_page")]
        public int LastPage { get; init; }
    }
}
