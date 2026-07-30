namespace DuckDNSClient;

internal enum UpdateOutcome
{
    NotAttempted,
    Success,
    Failure
}

internal sealed record ProtocolUpdateResult(
    string Protocol,
    string? DetectedAddress,
    UpdateOutcome Outcome,
    string Detail)
{
    public string ToDisplayText()
    {
        var address = DetectedAddress ?? "未探测到";
        var outcome = Outcome switch
        {
            UpdateOutcome.Success => "更新成功",
            UpdateOutcome.Failure => "更新失败",
            _ => "未更新"
        };

        return $"{Protocol}：{address} — {outcome}（{Detail}）";
    }
}

internal sealed record UpdateResult(
    bool IsConfigured,
    ProtocolUpdateResult Ipv4,
    ProtocolUpdateResult Ipv6,
    string Message)
{
    public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.Now;

    public bool IsSuccess =>
        IsConfigured &&
        Ipv4.Outcome == UpdateOutcome.Success &&
        Ipv6.Outcome != UpdateOutcome.Failure;

    public static UpdateResult NotConfigured() => new(
        false,
        new ProtocolUpdateResult("IPv4", null, UpdateOutcome.NotAttempted, "尚未配置"),
        new ProtocolUpdateResult("IPv6", null, UpdateOutcome.NotAttempted, "尚未配置"),
        "尚未配置");
}
