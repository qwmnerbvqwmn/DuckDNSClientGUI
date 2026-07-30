using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DuckDNSClient;

internal static class PublicAddressResolver
{
    private static readonly IPEndPoint Ipv6RouteProbe =
        new(IPAddress.Parse("2606:4700:4700::1111"), 53);

    public static async Task<IPAddress?> TryGetGlobalIpv6Async(CancellationToken cancellationToken)
    {
        try
        {
            using var socket = new Socket(
                AddressFamily.InterNetworkV6,
                SocketType.Dgram,
                ProtocolType.Udp);

            await socket.ConnectAsync(Ipv6RouteProbe, cancellationToken);
            var address = (socket.LocalEndPoint as IPEndPoint)?.Address;
            if (address is not null && IsGlobalUnicast(address))
            {
                return address;
            }
        }
        catch (Exception ex) when (
            ex is SocketException or
            InvalidOperationException or
            ObjectDisposedException)
        {
            AppLogger.Write($"IPv6 route probe did not find an address: {ex.Message}");
        }

        var fallbackAddress = FindPreferredGlobalIpv6();
        if (fallbackAddress is not null)
        {
            AppLogger.Write(
                $"Using global IPv6 address '{fallbackAddress}' from an active network adapter.");
        }

        return fallbackAddress;
    }

    private static IPAddress? FindPreferredGlobalIpv6()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(networkInterface =>
                    networkInterface.OperationalStatus == OperationalStatus.Up)
                .SelectMany(networkInterface =>
                {
                    var properties = networkInterface.GetIPProperties();
                    var hasIpv6Gateway = properties.GatewayAddresses.Any(gateway =>
                        gateway.Address.AddressFamily == AddressFamily.InterNetworkV6);

                    return properties.UnicastAddresses.Select(address => new
                    {
                        Address = address,
                        HasIpv6Gateway = hasIpv6Gateway,
                        IsPhysicalAdapter =
                            networkInterface.NetworkInterfaceType is
                                NetworkInterfaceType.Ethernet or
                                NetworkInterfaceType.Wireless80211
                    });
                })
                .Where(candidate =>
                    candidate.Address.DuplicateAddressDetectionState ==
                        DuplicateAddressDetectionState.Preferred &&
                    IsGlobalUnicast(candidate.Address.Address))
                .OrderBy(candidate => candidate.Address.IsTransient)
                .ThenByDescending(candidate => candidate.HasIpv6Gateway)
                .ThenByDescending(candidate => candidate.IsPhysicalAdapter)
                .Select(candidate => candidate.Address.Address)
                .FirstOrDefault();
        }
        catch (NetworkInformationException ex)
        {
            AppLogger.Write($"Could not enumerate IPv6 network adapters: {ex.Message}");
            return null;
        }
    }

    private static bool IsGlobalUnicast(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6 ||
            address.Equals(IPAddress.IPv6Any) ||
            address.Equals(IPAddress.IPv6None) ||
            IPAddress.IsLoopback(address) ||
            address.IsIPv6LinkLocal ||
            address.IsIPv6Multicast ||
            address.IsIPv6SiteLocal ||
            address.IsIPv4MappedToIPv6)
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        return (bytes[0] & 0xFE) != 0xFC;
    }
}
