using System.Net;
using System.Net.Http;
using System.Text;

namespace PluginSnatch.Sources.GMeh;

internal static class GMehHttpHelper
{
    public const string SiteBaseUrl = "https://g-meh.com/";
    public const string ApiBaseUrl = "https://api.g-meh.com/";

    public static async Task<string> GetStringAsync(
        HttpClient http,
        Uri uri,
        Uri? referer = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(http, HttpMethod.Get, uri, referer, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient http,
        HttpMethod method,
        Uri uri,
        Uri? referer = null,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(method, uri);
        ApplyDefaultHeaders(request, referer);
        return await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public static void ApplyDefaultHeaders(HttpRequestMessage request, Uri? referer = null)
    {
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        request.Headers.Referrer = referer ?? new Uri(SiteBaseUrl);
    }

    public static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(60)
        };

        if (!client.DefaultRequestHeaders.UserAgent.Any())
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        }

        return client;
    }
}
