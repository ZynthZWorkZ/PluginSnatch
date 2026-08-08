namespace PluginSnatch.Core;

public interface IPageContentProvider
{
    Task<string> GetHtmlAsync(
        Uri url,
        PageFetchOptions? options = null,
        CancellationToken cancellationToken = default);

    Task<string> ExecuteScriptOnPageAsync(
        Uri url,
        string script,
        PageFetchOptions? options = null,
        CancellationToken cancellationToken = default);
}
