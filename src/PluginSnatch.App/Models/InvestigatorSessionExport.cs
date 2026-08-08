namespace PluginSnatch.App.Models;

public sealed class InvestigatorSessionExport
{
    public required string Site { get; init; }

    public required string Query { get; init; }

    public required string Url { get; init; }

    public DateTimeOffset SavedAt { get; init; }

    public required IReadOnlyList<InvestigatorEvent> Events { get; init; }
}
