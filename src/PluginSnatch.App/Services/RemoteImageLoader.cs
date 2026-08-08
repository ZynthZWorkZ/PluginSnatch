using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PluginSnatch.App.Services;

public static class RemoteImageLoader
{
    private static readonly HttpClient HttpClient = CreateHttpClient();
    private static readonly SemaphoreSlim LoadGate = new(6, 6);

    public static async Task<ImageSource?> LoadAsync(
        string? imageUrl,
        string? sourceId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return null;
        }

        await LoadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var candidateUrl in GetCandidateUrls(imageUrl))
            {
                try
                {
                    var bytes = await DownloadBytesAsync(candidateUrl, sourceId, cancellationToken)
                        .ConfigureAwait(false);
                    if (bytes is null || bytes.Length == 0)
                    {
                        continue;
                    }

                    return CreateBitmap(bytes);
                }
                catch
                {
                    // Try the next candidate URL.
                }
            }

            return null;
        }
        finally
        {
            LoadGate.Release();
        }
    }

    private static async Task<byte[]?> DownloadBytesAsync(
        string url,
        string? sourceId,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        var referer = GetReferer(sourceId);
        if (referer is not null)
        {
            request.Headers.TryAddWithoutValidation("Referer", referer);
        }

        using var response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private static ImageSource CreateBitmap(byte[] bytes)
    {
        using var memory = new MemoryStream(bytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = memory;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = 128;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private static IEnumerable<string> GetCandidateUrls(string imageUrl)
    {
        yield return imageUrl;
        yield return $"https://wsrv.nl/?url={Uri.EscapeDataString(imageUrl)}&w=128&output=jpg";
    }

    private static string? GetReferer(string? sourceId) =>
        sourceId switch
        {
            "filecr" => "https://filecr.com/",
            "4download" => "https://4download.net/",
            "appstorrent" => "https://appstorrent.ru/",
            "gmeh" => "https://g-meh.com/",
            _ => null
        };

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        return client;
    }
}
