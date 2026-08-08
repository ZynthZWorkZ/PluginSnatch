namespace PluginSnatch.App.Models;

public sealed class SitePreset
{
    public required string Name { get; init; }

    public required string SearchUrlTemplate { get; init; }

    public string BuildUrl(string query)
    {
        var encoded = Uri.EscapeDataString(query.Trim());
        return SearchUrlTemplate.Replace("{query}", encoded, StringComparison.Ordinal);
    }
}
