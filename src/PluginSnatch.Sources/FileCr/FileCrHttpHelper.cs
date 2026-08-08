using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;

namespace PluginSnatch.Sources.FileCr;

internal static class FileCrHttpHelper
{
    public static async Task<string> GetStringAsync(
        HttpClient http,
        Uri uri,
        CancellationToken cancellationToken,
        bool useFileCrSession = false)
    {
        Exception? lastError = null;

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var response = await SendGetAsync(http, uri, cancellationToken, useFileCrSession)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (Exception ex) when (attempt < 3 && IsTransient(ex))
            {
                lastError = ex;
                await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt), cancellationToken).ConfigureAwait(false);
            }
        }

        throw new HttpRequestException(
            $"Failed to download {uri} after 3 attempts.",
            lastError);
    }

    public static async Task<HttpResponseMessage> SendGetAsync(
        HttpClient http,
        Uri uri,
        CancellationToken cancellationToken,
        bool useFileCrSession = false)
    {
        if (!useFileCrSession)
        {
            return await http.GetAsync(uri, cancellationToken).ConfigureAwait(false);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        ApplySessionHeaders(request);
        return await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public static void ApplySessionHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("Cookie", FileCrSession.BuildCookieHeader());
        request.Headers.TryAddWithoutValidation(
            "Accept",
            "text/html,application/json,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
    }

    private static bool IsTransient(Exception ex) =>
        ex is HttpRequestException or IOException or TaskCanceledException ||
        ex.InnerException is HttpRequestException or IOException;
}
