using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PluginSnatch.Core;

namespace PluginSnatch.App.Services;

public sealed class WebView2PageContentProvider : IPageContentProvider
{
    private readonly WebView2 _browser;
    private readonly Dispatcher _dispatcher;
    private readonly SemaphoreSlim _navigationLock = new(1, 1);

    public WebView2PageContentProvider(WebView2 browser, Dispatcher dispatcher)
    {
        _browser = browser;
        _dispatcher = dispatcher;
    }

    public Task<string> GetHtmlAsync(
        Uri url,
        PageFetchOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RunOnPageAsync(
            url,
            options,
            async core =>
            {
                var json = await core.ExecuteScriptAsync("document.documentElement.outerHTML")
                    .ConfigureAwait(true);
                return JsonSerializer.Deserialize<string>(json)
                    ?? throw new InvalidOperationException("Failed to read page HTML from WebView2.");
            },
            cancellationToken);

    public Task<string> ExecuteScriptOnPageAsync(
        Uri url,
        string script,
        PageFetchOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RunOnPageAsync(url, options, core => core.ExecuteScriptAsync(script), cancellationToken);

    private async Task<string> RunOnPageAsync(
        Uri url,
        PageFetchOptions? options,
        Func<CoreWebView2, Task<string>> action,
        CancellationToken cancellationToken)
    {
        await _navigationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var fetchOptions = options ?? PageFetchOptions.Default;
            return await (_dispatcher.CheckAccess()
                ? RunOnPageCoreAsync(url, fetchOptions, action, cancellationToken)
                : _dispatcher.Invoke(() => RunOnPageCoreAsync(url, fetchOptions, action, cancellationToken)));
        }
        finally
        {
            _navigationLock.Release();
        }
    }

    private async Task<string> RunOnPageCoreAsync(
        Uri url,
        PageFetchOptions options,
        Func<CoreWebView2, Task<string>> action,
        CancellationToken cancellationToken)
    {
        var core = _browser.CoreWebView2
            ?? throw new InvalidOperationException("WebView2 is not initialized yet.");

        await NavigateAsync(core, url, options, cancellationToken).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        return await action(core).ConfigureAwait(true);
    }

    private static async Task NavigateAsync(
        CoreWebView2 core,
        Uri url,
        PageFetchOptions options,
        CancellationToken cancellationToken)
    {
        var translate = options.TranslateToEnglish && AppstorrentEnglishHelper.IsAppstorrent(url);

        if (translate)
        {
            await AppstorrentEnglishHelper.PrepareAsync(core, cancellationToken);
        }

        await NavigateOnceAsync(core, url, cancellationToken);

        if (translate)
        {
            await AppstorrentEnglishHelper.EnsureTranslatedPageAsync(core, cancellationToken);
            await NavigateOnceAsync(core, url, cancellationToken);
            await Task.Delay(600, cancellationToken).ConfigureAwait(true);
            return;
        }

        await Task.Delay(350, cancellationToken).ConfigureAwait(true);
    }

    private static async Task NavigateOnceAsync(
        CoreWebView2 core,
        Uri url,
        CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            core.NavigationCompleted -= OnNavigationCompleted;
            completion.TrySetResult(e);
        }

        using var cancellationRegistration = cancellationToken.Register(() =>
            completion.TrySetCanceled(cancellationToken));

        core.NavigationCompleted += OnNavigationCompleted;
        core.Navigate(url.AbsoluteUri);

        var navigation = await completion.Task.ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();

        if (!navigation.IsSuccess)
        {
            throw new InvalidOperationException(
                $"Failed to load {url}: {navigation.WebErrorStatus}");
        }
    }
}
