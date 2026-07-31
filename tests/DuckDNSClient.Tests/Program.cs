using System.Net;
using System.Net.Http;
using DuckDNSClient;

namespace DuckDNSClient.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static async Task<int> Main(string[] args)
    {
        await RunAsync("Single instance signals the primary process", TestSingleInstanceSignalAsync);
        await RunAsync("Dual-stack update sends explicit IPv4 and IPv6", TestDualStackRequestAsync);
        await RunAsync("IPv6 rejection is reported explicitly", TestIpv6FailureStatusAsync);
        if (args.Contains("--skip-environment-tests", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine("[SKIP] Global IPv6 resolver finds the physical adapter");
        }
        else
        {
            await RunAsync("Global IPv6 resolver finds the physical adapter", TestIpv6ResolverAsync);
        }

        await RunAsync("Visible log entries include occurrence time", TestLogTimestampAsync);

        if (args.Contains("--live", StringComparer.OrdinalIgnoreCase))
        {
            await RunAsync("LIVE DuckDNS immediate update", TestLiveUpdateAsync);
        }

        Console.WriteLine();
        Console.WriteLine($"Result: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static Task TestSingleInstanceSignalAsync()
    {
        var instanceId = $"Test_{Guid.NewGuid():N}";
        using var primary = new SingleInstanceCoordinator(instanceId);
        using var secondary = new SingleInstanceCoordinator(instanceId);

        Assert(primary.IsPrimaryInstance, "The first coordinator must be primary.");
        Assert(!secondary.IsPrimaryInstance, "The second coordinator must not be primary.");

        secondary.SignalPrimaryInstance();
        Assert(
            primary.ShowSettingsWaitHandle.WaitOne(TimeSpan.FromSeconds(1)),
            "The primary process did not receive the show-settings signal.");
        return Task.CompletedTask;
    }

    private static async Task TestDualStackRequestAsync()
    {
        var handler = new RecordingHttpMessageHandler(
            Response("OK\n203.0.113.42\n\nUPDATED"),
            Response("OK"));
        using var updater = new DuckDnsUpdater(
            new HttpClient(handler),
            _ => Task.FromResult<IPAddress?>(IPAddress.Parse("2001:db8::1234")));

        var result = await updater.UpdateAsync(TestConfig(), CancellationToken.None);

        Assert(result.IsSuccess, result.Message);
        Assert(result.Ipv4.Outcome == UpdateOutcome.Success, result.Ipv4.ToDisplayText());
        Assert(result.Ipv6.Outcome == UpdateOutcome.Success, result.Ipv6.ToDisplayText());
        Assert(handler.Requests.Count == 2, "A dual-stack update must make two requests.");

        var firstQuery = Uri.UnescapeDataString(handler.Requests[0].Query);
        var secondQuery = Uri.UnescapeDataString(handler.Requests[1].Query);
        Assert(
            firstQuery.Contains("ip=&verbose=true", StringComparison.Ordinal),
            $"Unexpected IPv4 query: {firstQuery}");
        Assert(
            secondQuery.Contains("ip=203.0.113.42", StringComparison.Ordinal),
            $"Explicit IPv4 is missing: {secondQuery}");
        Assert(
            secondQuery.Contains("ipv6=2001:db8::1234", StringComparison.Ordinal),
            $"Explicit IPv6 is missing: {secondQuery}");
    }

    private static async Task TestIpv6FailureStatusAsync()
    {
        var handler = new RecordingHttpMessageHandler(
            Response("OK\n203.0.113.42\n\nUPDATED"),
            Response("KO"));
        using var updater = new DuckDnsUpdater(
            new HttpClient(handler),
            _ => Task.FromResult<IPAddress?>(IPAddress.Parse("2001:db8::1234")));

        var result = await updater.UpdateAsync(TestConfig(), CancellationToken.None);

        Assert(!result.IsSuccess, "IPv6 rejection must fail the combined update.");
        Assert(result.Ipv4.Outcome == UpdateOutcome.Success, result.Ipv4.ToDisplayText());
        Assert(result.Ipv6.Outcome == UpdateOutcome.Failure, result.Ipv6.ToDisplayText());
        Assert(
            result.Ipv6.ToDisplayText().Contains("更新失败", StringComparison.Ordinal),
            "IPv6 status must explicitly say 更新失败.");
        Assert(
            result.Ipv6.DetectedAddress == "2001:db8::1234",
            "The detected IPv6 address must remain visible after failure.");
    }

    private static async Task TestIpv6ResolverAsync()
    {
        var address = await PublicAddressResolver.TryGetGlobalIpv6Async(CancellationToken.None);
        Assert(address is not null, "No global IPv6 address was detected.");

        var bytes = address!.GetAddressBytes();
        Assert((bytes[0] & 0xFE) != 0xFC, $"A private ULA address was selected: {address}");
        Console.WriteLine($"       detected IPv6: {address}");
    }

    private static Task TestLogTimestampAsync()
    {
        var timestamp = new DateTimeOffset(2026, 7, 31, 7, 12, 28, TimeSpan.FromHours(8));
        var entry = new UpdateLogEntry(timestamp, "立即更新 DNS 完成");

        Assert(
            entry.ToDisplayText() == "[2026-07-31 07:12:28] 立即更新 DNS 完成",
            $"Unexpected visible log format: {entry.ToDisplayText()}");
        return Task.CompletedTask;
    }

    private static async Task TestLiveUpdateAsync()
    {
        var config = ConfigStore.Load();
        Assert(config.IsComplete, "Saved Domain/Token configuration is missing.");

        using var updater = new DuckDnsUpdater();
        var result = await updater.UpdateAsync(config, CancellationToken.None);

        Console.WriteLine($"       {result.Ipv4.ToDisplayText()}");
        Console.WriteLine($"       {result.Ipv6.ToDisplayText()}");
        Assert(result.Ipv4.Outcome == UpdateOutcome.Success, result.Ipv4.ToDisplayText());
        Assert(
            result.Ipv6.Outcome == UpdateOutcome.Success,
            "This machine has a global IPv6 address, so the live IPv6 update must succeed. " +
            result.Ipv6.ToDisplayText());
        Assert(result.IsSuccess, result.Message);
    }

    private static AppConfig TestConfig() => new()
    {
        Domain = "unit-test-domain",
        Token = "unit-test-token"
    };

    private static HttpResponseMessage Response(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body)
    };

    private static async Task RunAsync(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}");
            Console.WriteLine($"       {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class RecordingHttpMessageHandler(
        params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);

        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri ?? throw new InvalidOperationException("Request URI is missing."));
            if (_responses.Count == 0)
            {
                throw new InvalidOperationException("No fake response was configured.");
            }

            return Task.FromResult(_responses.Dequeue());
        }
    }
}
