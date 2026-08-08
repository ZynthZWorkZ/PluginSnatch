namespace PluginSnatch.Core;

public enum SourceSearchState
{
    Pending,
    Running,
    Completed,
    Failed
}

public sealed record SourceSearchProgress(
    string SourceId,
    SourceSearchState State,
    string? ErrorMessage,
    int ResultCount);

public sealed record SourceSearchOutcome(
    string SourceId,
    string DisplayName,
    IReadOnlyList<SearchResult> Results,
    string? ErrorMessage)
{
    public bool IsSuccess => ErrorMessage is null;
}

public sealed record AggregatedSearchResult(
    IReadOnlyList<SearchResult> Results,
    IReadOnlyList<SourceSearchOutcome> Outcomes);

public sealed class SearchAggregator
{
    public async Task<AggregatedSearchResult> SearchAsync(
        IEnumerable<ISearchSource> sources,
        string query,
        IProgress<SourceSearchProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var sourceList = sources.ToList();
        if (sourceList.Count == 0)
        {
            return new AggregatedSearchResult([], []);
        }

        var tasks = sourceList.Select(source => SearchOneAsync(source, query, progress, cancellationToken));
        var outcomes = await Task.WhenAll(tasks);

        var combined = outcomes
            .SelectMany(outcome => outcome.Results)
            .ToList();

        return new AggregatedSearchResult(combined, outcomes);
    }

    private static async Task<SourceSearchOutcome> SearchOneAsync(
        ISearchSource source,
        string query,
        IProgress<SourceSearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new SourceSearchProgress(
            source.Id,
            SourceSearchState.Running,
            null,
            0));

        try
        {
            var results = await source.SearchAsync(query, cancellationToken);
            progress?.Report(new SourceSearchProgress(
                source.Id,
                SourceSearchState.Completed,
                null,
                results.Count));

            return new SourceSearchOutcome(source.Id, source.DisplayName, results, null);
        }
        catch (Exception ex)
        {
            progress?.Report(new SourceSearchProgress(
                source.Id,
                SourceSearchState.Failed,
                ex.Message,
                0));

            return new SourceSearchOutcome(source.Id, source.DisplayName, [], ex.Message);
        }
    }
}
