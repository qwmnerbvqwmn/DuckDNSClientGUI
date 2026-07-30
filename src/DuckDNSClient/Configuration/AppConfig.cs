namespace DuckDNSClient;

internal sealed class AppConfig
{
    public string Domain { get; set; } = string.Empty;

    public string Token { get; set; } = string.Empty;

    public int UpdateIntervalMinutes { get; set; } = 5;

    public bool StartWithWindows { get; set; }

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Domain) &&
        !string.IsNullOrWhiteSpace(Token);
}
