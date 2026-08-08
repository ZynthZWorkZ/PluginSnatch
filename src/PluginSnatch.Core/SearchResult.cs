namespace PluginSnatch.Core;

public sealed record SearchResult(
    string SourceId,
    string Title,
    string Url,
    string? Description = null,
    string? ImageUrl = null,
    string? Platform = null);
