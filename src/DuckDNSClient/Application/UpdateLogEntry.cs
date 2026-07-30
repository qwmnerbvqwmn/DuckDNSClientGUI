namespace DuckDNSClient;

internal sealed record UpdateLogEntry(DateTimeOffset Timestamp, string Message)
{
    public string ToDisplayText() => $"[{Timestamp:yyyy-MM-dd HH:mm:ss}] {Message}";
}
