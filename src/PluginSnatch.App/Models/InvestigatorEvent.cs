namespace PluginSnatch.App.Models;

public sealed class InvestigatorEvent
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;

    public InvestigatorEventKind Kind { get; init; }

    public string Message { get; init; } = string.Empty;

    public string? Url { get; init; }

    public bool? IsSuccess { get; init; }

    public int? HttpStatus { get; init; }

    public string? Method { get; init; }

    public string? ResourceType { get; init; }

    public string? RequestBody { get; init; }

    public string? ResponseBody { get; init; }

    public string? RequestBodyPreview =>
        RequestBody switch
        {
            null => null,
            { Length: <= 500 } => RequestBody,
            _ => RequestBody[..500] + "…"
        };

    public string? ResponseBodyPreview =>
        ResponseBody switch
        {
            null => null,
            { Length: <= 500 } => ResponseBody,
            _ => ResponseBody[..500] + "…"
        };

    public string DisplayLine =>
        $"[{Timestamp:HH:mm:ss.fff}] {Kind}: {Message}";
}
