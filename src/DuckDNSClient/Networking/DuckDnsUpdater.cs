using System.Net;
using System.Net.Sockets;

namespace DuckDNSClient;

internal sealed class DuckDnsUpdater : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly Func<CancellationToken, Task<IPAddress?>> _resolveIpv6Async;

    public DuckDnsUpdater()
        : this(
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
            PublicAddressResolver.TryGetGlobalIpv6Async)
    {
    }

    internal DuckDnsUpdater(
        HttpClient httpClient,
        Func<CancellationToken, Task<IPAddress?>> resolveIpv6Async)
    {
        _httpClient = httpClient;
        _resolveIpv6Async = resolveIpv6Async;
    }

    public async Task<UpdateResult> UpdateAsync(AppConfig config, CancellationToken cancellationToken)
    {
        if (!config.IsComplete)
        {
            return UpdateResult.NotConfigured();
        }

        var domain = config.Domain.Trim();
        var token = config.Token.Trim();
        var baseUrl =
            $"https://www.duckdns.org/update?domains={Uri.EscapeDataString(domain)}" +
            $"&token={Uri.EscapeDataString(token)}";
        IPAddress? ipv6Address = null;

        try
        {
            ipv6Address = await _resolveIpv6Async(cancellationToken);

            // DuckDNS can auto-detect IPv4 only. Verbose mode returns the detected
            // address so it can be supplied explicitly with IPv6 in a second call.
            var ipv4Response = await SendUpdateAsync(
                $"{baseUrl}&ip=&verbose=true",
                cancellationToken);

            if (!ipv4Response.IsSuccess)
            {
                var detail = $"DuckDNS 返回 {ipv4Response.FirstLine}";
                AppLogger.Write(
                    $"IPv4 update rejected for domain '{domain}'. " +
                    $"HTTP {(int)ipv4Response.StatusCode}, response '{ipv4Response.ResponseBody}'.");
                return CreateIpv4Failure(ipv6Address, detail);
            }

            var ipv4Address = ParseVerboseIpv4(ipv4Response.ResponseBody);
            if (ipv4Address is null)
            {
                const string detail = "DuckDNS 接受请求，但响应中没有可解析的 IPv4";
                AppLogger.Write($"{detail} for domain '{domain}'.");
                return CreateIpv4Failure(ipv6Address, detail);
            }

            var ipv4Result = new ProtocolUpdateResult(
                "IPv4",
                ipv4Address.ToString(),
                UpdateOutcome.Success,
                "DuckDNS 已确认");

            if (ipv6Address is null)
            {
                AppLogger.Write(
                    $"IPv4 update succeeded for domain '{domain}', but no global IPv6 was detected.");
                return new UpdateResult(
                    true,
                    ipv4Result,
                    new ProtocolUpdateResult(
                        "IPv6",
                        null,
                        UpdateOutcome.NotAttempted,
                        "未探测到可用的全局 IPv6"),
                    "IPv4 更新成功；IPv6 未更新");
            }

            var dualStackUrl =
                $"{baseUrl}&ip={Uri.EscapeDataString(ipv4Address.ToString())}" +
                $"&ipv6={Uri.EscapeDataString(ipv6Address.ToString())}";
            var ipv6Response = await SendUpdateAsync(dualStackUrl, cancellationToken);
            if (!ipv6Response.IsSuccess)
            {
                var detail = $"DuckDNS 返回 {ipv6Response.FirstLine}";
                AppLogger.Write(
                    $"IPv6 update rejected for domain '{domain}'. " +
                    $"HTTP {(int)ipv6Response.StatusCode}, response '{ipv6Response.ResponseBody}'.");
                return new UpdateResult(
                    true,
                    ipv4Result,
                    new ProtocolUpdateResult(
                        "IPv6",
                        ipv6Address.ToString(),
                        UpdateOutcome.Failure,
                        detail),
                    "IPv4 更新成功；IPv6 更新失败");
            }

            AppLogger.Write(
                $"Update succeeded for domain '{domain}' " +
                $"(IPv4: {ipv4Address}, IPv6: {ipv6Address}).");
            return new UpdateResult(
                true,
                ipv4Result,
                new ProtocolUpdateResult(
                    "IPv6",
                    ipv6Address.ToString(),
                    UpdateOutcome.Success,
                    "DuckDNS 已确认"),
                "IPv4 / IPv6 更新成功");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            AppLogger.Write($"Update timed out for domain '{domain}'.");
            return CreateTransportFailure(ipv6Address, "请求超时");
        }
        catch (HttpRequestException ex)
        {
            AppLogger.Write($"Network error while updating domain '{domain}': {ex.Message}");
            return CreateTransportFailure(ipv6Address, "网络不可用");
        }
        catch (Exception ex)
        {
            AppLogger.Write($"Unexpected update error for domain '{domain}': {ex.Message}");
            return CreateTransportFailure(ipv6Address, $"未预期错误：{ex.Message}");
        }
    }

    private async Task<DuckDnsResponse> SendUpdateAsync(
        string url,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(url, cancellationToken);
        var responseBody = (await response.Content.ReadAsStringAsync(cancellationToken)).Trim();
        var firstLine = responseBody
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()
            ?.Trim() ?? string.Empty;

        return new DuckDnsResponse(
            response.StatusCode,
            responseBody,
            firstLine,
            response.StatusCode == HttpStatusCode.OK &&
            firstLine.Equals("OK", StringComparison.OrdinalIgnoreCase));
    }

    private static IPAddress? ParseVerboseIpv4(string responseBody)
    {
        var lines = responseBody
            .Split('\n', StringSplitOptions.None)
            .Select(line => line.Trim())
            .ToArray();

        return lines.Length > 1 &&
               IPAddress.TryParse(lines[1], out var address) &&
               address.AddressFamily == AddressFamily.InterNetwork
            ? address
            : null;
    }

    private static UpdateResult CreateIpv4Failure(IPAddress? ipv6Address, string detail) => new(
        true,
        new ProtocolUpdateResult("IPv4", null, UpdateOutcome.Failure, detail),
        new ProtocolUpdateResult(
            "IPv6",
            ipv6Address?.ToString(),
            UpdateOutcome.NotAttempted,
            "IPv4 更新失败，因此未提交 IPv6"),
        "IPv4 更新失败；IPv6 未更新");

    private static UpdateResult CreateTransportFailure(IPAddress? ipv6Address, string detail) => new(
        true,
        new ProtocolUpdateResult("IPv4", null, UpdateOutcome.Failure, detail),
        new ProtocolUpdateResult(
            "IPv6",
            ipv6Address?.ToString(),
            UpdateOutcome.NotAttempted,
            $"未提交：{detail}"),
        "更新失败");

    public void Dispose() => _httpClient.Dispose();

    private sealed record DuckDnsResponse(
        HttpStatusCode StatusCode,
        string ResponseBody,
        string FirstLine,
        bool IsSuccess);
}
