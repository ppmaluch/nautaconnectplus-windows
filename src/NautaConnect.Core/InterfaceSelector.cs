using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace NautaConnect.Core;

/// <summary>An active network adapter, reduced to what route selection needs.</summary>
internal sealed class AdapterInfo
{
    public AdapterInfo(int index, bool isPhysical, IPAddress? ipv4, bool hasGateway, IReadOnlyList<IPAddress> dnsServers)
    {
        Index = index;
        IsPhysical = isPhysical;
        IPv4 = ipv4;
        HasGateway = hasGateway;
        DnsServers = dnsServers;
    }

    public int Index { get; }
    public bool IsPhysical { get; }
    public IPAddress? IPv4 { get; }
    public bool HasGateway { get; }
    public IReadOnlyList<IPAddress> DnsServers { get; }
}

/// <summary>
/// Decides whether portal traffic must be pinned to a physical adapter (Wi-Fi or
/// Ethernet) because a VPN tunnel owns the route the system would otherwise use.
/// </summary>
internal static class InterfaceSelector
{
    private static readonly string[] VirtualAdapterMarkers =
    {
        "tap-", "wintun", "wireguard", "openvpn", "vpn", "virtual", "hyper-v", "vmware",
        "tailscale", "zerotier", "loopback", "tunnel", "nordlynx", "anyconnect", "fortinet",
        "surfshark", "proton", "mullvad", "expressvpn", "windscribe", "globalprotect", "pangp",
        "sonicwall", "cloudflare warp", "outline",
    };

    /// <summary>
    /// Returns the adapter to bind to, or null when no bypass is needed or possible:
    /// the system route already uses a physical adapter, the route is unknown, or
    /// there is no usable physical adapter.
    /// </summary>
    public static AdapterInfo? ChooseBypass(IReadOnlyList<AdapterInfo> adapters, int? bestInterfaceIndex)
    {
        List<AdapterInfo> physical = adapters
            .Where(a => a.IsPhysical && a.IPv4 != null && a.HasGateway)
            .ToList();

        if (physical.Count == 0 || bestInterfaceIndex is null)
        {
            return null;
        }
        if (physical.Any(a => a.Index == bestInterfaceIndex.Value))
        {
            return null;
        }
        return physical[0];
    }

    /// <summary>
    /// True for real Ethernet/Wi-Fi hardware. Several VPN drivers (TAP, Wintun)
    /// report themselves as Ethernet, so the adapter description is checked too.
    /// </summary>
    public static bool IsPhysical(NetworkInterfaceType type, string description)
    {
        bool physicalType = type == NetworkInterfaceType.Ethernet
            || type == NetworkInterfaceType.Wireless80211
            || type == NetworkInterfaceType.GigabitEthernet
            || type == NetworkInterfaceType.FastEthernetT
            || type == NetworkInterfaceType.FastEthernetFx
            || type == NetworkInterfaceType.Ethernet3Megabit;
        if (!physicalType)
        {
            return false;
        }

        string lower = (description ?? string.Empty).ToLowerInvariant();
        return !VirtualAdapterMarkers.Any(lower.Contains);
    }
}

/// <summary>Reads the live adapter list and routing decision from Windows.</summary>
internal static class NetworkSnapshot
{
    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint destinationAddress, out uint bestInterfaceIndex);

    public static List<AdapterInfo> Capture()
    {
        var adapters = new List<AdapterInfo>();
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            return adapters;
        }

        foreach (NetworkInterface nic in interfaces)
        {
            if (nic.OperationalStatus != OperationalStatus.Up
                || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            try
            {
                IPInterfaceProperties properties = nic.GetIPProperties();
                IPv4InterfaceProperties? ipv4Properties = properties.GetIPv4Properties();
                if (ipv4Properties == null)
                {
                    continue;
                }

                IPAddress? address = properties.UnicastAddresses
                    .Select(a => a.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IsLinkLocal(a));
                bool hasGateway = properties.GatewayAddresses
                    .Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                List<IPAddress> dns = properties.DnsAddresses
                    .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                    .ToList();

                adapters.Add(new AdapterInfo(
                    ipv4Properties.Index,
                    InterfaceSelector.IsPhysical(nic.NetworkInterfaceType, nic.Description + " " + nic.Name),
                    address,
                    hasGateway,
                    dns));
            }
            catch (NetworkInformationException)
            {
                // Adapter without IPv4 support or one that vanished mid-enumeration.
            }
        }
        return adapters;
    }

    /// <summary>Index of the adapter Windows would route this IPv4 destination through.</summary>
    public static int? BestInterfaceIndex(IPAddress destination)
    {
        if (destination.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }
        try
        {
            // The API takes the address in network byte order, which is the in-memory layout.
            uint address = BitConverter.ToUInt32(destination.GetAddressBytes(), 0);
            return GetBestInterface(address, out uint index) == 0 ? (int)index : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static bool IsLinkLocal(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }
}
