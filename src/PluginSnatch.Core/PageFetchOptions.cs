namespace PluginSnatch.Core;

public sealed record PageFetchOptions(bool TranslateToEnglish = false)
{
    public static PageFetchOptions Default { get; } = new();

    public static PageFetchOptions English { get; } = new(TranslateToEnglish: true);
}
