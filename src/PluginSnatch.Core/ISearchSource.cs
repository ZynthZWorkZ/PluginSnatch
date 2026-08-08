namespace PluginSnatch.Core;

public interface ISearchSource
{
    string Id { get; }

    string DisplayName { get; }

    Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken cancellationToken = default);
}
