using Microsoft.Web.WebView2.Core;

namespace PluginSnatch.App.Services;

internal static class AppstorrentEnglishHelper
{
    public const string GoogTransValue = "/ru/en";

    public static bool IsAppstorrent(Uri url) =>
        url.Host.Contains("appstorrent.ru", StringComparison.OrdinalIgnoreCase);

    public static Task PrepareAsync(CoreWebView2 core, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        return SetTranslateCookieAsync(core);
    }

    public static async Task EnsureTranslatedPageAsync(
        CoreWebView2 core,
        CancellationToken cancellationToken)
    {
        await SetTranslateCookieAsync(core);

        await core.ExecuteScriptAsync(
            """
            document.cookie = "googtrans=/ru/en;path=/;domain=.appstorrent.ru";
            document.cookie = "googtrans=/ru/en;path=/;domain=appstorrent.ru";
            """);

        cancellationToken.ThrowIfCancellationRequested();
        await Task.Delay(500, cancellationToken);
    }

    private static Task SetTranslateCookieAsync(CoreWebView2 core)
    {
        var manager = core.CookieManager;

        foreach (var domain in new[] { ".appstorrent.ru", "appstorrent.ru" })
        {
            var cookie = manager.CreateCookie("googtrans", GoogTransValue, domain, "/");
            cookie.IsSecure = true;
            cookie.SameSite = CoreWebView2CookieSameSiteKind.None;
            manager.AddOrUpdateCookie(cookie);
        }

        return Task.CompletedTask;
    }
}
