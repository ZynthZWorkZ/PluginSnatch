namespace PluginSnatch.Core;

public sealed record DownloadLink(
    string Label,
    string Url,
    string? Host = null);
