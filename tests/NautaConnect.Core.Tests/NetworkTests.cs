using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using NautaConnect.Core;
using Xunit;

namespace NautaConnect.Core.Tests;

public class InterfaceSelectorTests
{
    private static AdapterInfo Adapter(int index, bool physical, string? ip = "192.168.1.10", bool gateway = true) =>
        new(index, physical, ip == null ? null : IPAddress.Parse(ip), gateway, new[] { IPAddress.Parse("192.168.1.1") });

    [Fact]
    public void NoBypassWhenSystemRouteUsesPhysicalAdapter()
    {
        var adapters = new List<AdapterInfo> { Adapter(7, physical: true), Adapter(22, physical: false, ip: "10.8.0.2") };
        Assert.Null(InterfaceSelector.ChooseBypass(adapters, 7));
    }

    [Fact]
    public void BypassesThroughPhysicalAdapterWhenVpnOwnsTheRoute()
    {
        var adapters = new List<AdapterInfo> { Adapter(7, physical: true), Adapter(22, physical: false, ip: "10.8.0.2") };
        AdapterInfo? chosen = InterfaceSelector.ChooseBypass(adapters, 22);
        Assert.NotNull(chosen);
        Assert.Equal(7, chosen!.Index);
    }

    [Fact]
    public void NoBypassWithoutUsablePhysicalAdapterOrKnownRoute()
    {
        var vpnOnly = new List<AdapterInfo> { Adapter(22, physical: false, ip: "10.8.0.2") };
        Assert.Null(InterfaceSelector.ChooseBypass(vpnOnly, 22));

        var noGateway = new List<AdapterInfo> { Adapter(7, physical: true, gateway: false) };
        Assert.Null(InterfaceSelector.ChooseBypass(noGateway, 22));

        var noAddress = new List<AdapterInfo> { Adapter(7, physical: true, ip: null) };
        Assert.Null(InterfaceSelector.ChooseBypass(noAddress, 22));

        var normal = new List<AdapterInfo> { Adapter(7, physical: true) };
        Assert.Null(InterfaceSelector.ChooseBypass(normal, null));
    }

    [Theory]
    [InlineData(NetworkInterfaceType.Wireless80211, "Intel(R) Wi-Fi 6 AX201 160MHz", true)]
    [InlineData(NetworkInterfaceType.Ethernet, "Realtek PCIe GbE Family Controller", true)]
    [InlineData(NetworkInterfaceType.Ethernet, "TAP-Windows Adapter V9", false)]
    [InlineData(NetworkInterfaceType.Ethernet, "Hyper-V Virtual Ethernet Adapter", false)]
    [InlineData(NetworkInterfaceType.Ethernet, "WireGuard Tunnel", false)]
    [InlineData(NetworkInterfaceType.Ethernet, "ProtonVPN TUN", false)]
    [InlineData(NetworkInterfaceType.Ethernet, "Surfshark Wintun", false)]
    [InlineData(NetworkInterfaceType.Tunnel, "Some Tunnel", false)]
    [InlineData(NetworkInterfaceType.Ppp, "PPP adapter", false)]
    [InlineData(NetworkInterfaceType.Loopback, "Software Loopback Interface 1", false)]
    public void ClassifiesPhysicalAdapters(NetworkInterfaceType type, string description, bool expected)
    {
        Assert.Equal(expected, InterfaceSelector.IsPhysical(type, description));
    }
}

public class MiniDnsTests
{
    [Fact]
    public void BuildsStandardAQuery()
    {
        byte[] query = MiniDns.BuildQuery("secure.etecsa.net", 0x1234);

        byte[] expected =
        {
            0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            6, (byte)'s', (byte)'e', (byte)'c', (byte)'u', (byte)'r', (byte)'e',
            6, (byte)'e', (byte)'t', (byte)'e', (byte)'c', (byte)'s', (byte)'a',
            3, (byte)'n', (byte)'e', (byte)'t',
            0, 0x00, 0x01, 0x00, 0x01,
        };
        Assert.Equal(expected, query);
    }

    [Fact]
    public void RejectsInvalidHostName()
    {
        Assert.Throws<ArgumentException>(() => MiniDns.BuildQuery("bad..host", 1));
    }

    private static byte[] Response(ushort id, byte flagsLow, params byte[][] answers)
    {
        var message = new MemoryStream();
        byte[] query = MiniDns.BuildQuery("a.b", id);
        message.Write(query, 0, query.Length);
        byte[] bytes = message.ToArray();
        bytes[2] = 0x81;
        bytes[3] = flagsLow;
        bytes[7] = (byte)answers.Length;

        var full = new MemoryStream();
        full.Write(bytes, 0, bytes.Length);
        foreach (byte[] answer in answers)
        {
            full.Write(answer, 0, answer.Length);
        }
        return full.ToArray();
    }

    private static byte[] Answer(byte type, params byte[] data)
    {
        var record = new List<byte> { 0xC0, 0x0C, 0x00, type, 0x00, 0x01, 0x00, 0x00, 0x00, 0x3C, 0x00, (byte)data.Length };
        record.AddRange(data);
        return record.ToArray();
    }

    [Fact]
    public void ParsesARecordsSkippingCnames()
    {
        byte[] response = Response(
            0x1234,
            0x80,
            Answer(5, 0xC0, 0x0C),
            Answer(1, 190, 6, 81, 229));

        List<IPAddress> addresses = MiniDns.ParseARecords(response, 0x1234);
        Assert.Equal(IPAddress.Parse("190.6.81.229"), Assert.Single(addresses));
    }

    [Fact]
    public void IgnoresMismatchedIdErrorsAndTruncatedData()
    {
        byte[] good = Response(0x1234, 0x80, Answer(1, 190, 6, 81, 229));
        Assert.Empty(MiniDns.ParseARecords(good, 0x9999));

        byte[] nxDomain = Response(0x1234, 0x83);
        Assert.Empty(MiniDns.ParseARecords(nxDomain, 0x1234));

        byte[] truncated = new byte[good.Length - 2];
        Array.Copy(good, truncated, truncated.Length);
        Assert.Empty(MiniDns.ParseARecords(truncated, 0x1234));

        Assert.Empty(MiniDns.ParseARecords(new byte[5], 0x1234));
    }
}

public class DirectPortalTransportTests
{
    [Theory]
    [InlineData(System.Net.Sockets.SocketError.AccessDenied, true)]
    [InlineData(System.Net.Sockets.SocketError.NetworkUnreachable, true)]
    [InlineData(System.Net.Sockets.SocketError.AddressNotAvailable, true)]
    [InlineData(System.Net.Sockets.SocketError.TimedOut, false)]
    [InlineData(System.Net.Sockets.SocketError.ConnectionRefused, false)]
    public void OnlyLocalRefusalsFallBackToTheSystemRoute(System.Net.Sockets.SocketError error, bool expected)
    {
        Assert.Equal(expected, DirectPortalTransport.IsLocalRefusal(error));
    }

    [Fact]
    public void UnpinnedRoutePrefersTheSystemResolvedAddress()
    {
        var pinned = new PortalRoute(IPAddress.Parse("10.0.0.1"), IPAddress.Parse("192.168.1.10"), 7, IPAddress.Parse("190.6.81.229"));
        PortalRoute unpinned = pinned.WithoutPinning();
        Assert.False(unpinned.IsPinned);
        Assert.Equal(IPAddress.Parse("190.6.81.229"), unpinned.RemoteAddress);

        var noSystem = new PortalRoute(IPAddress.Parse("10.0.0.1"), IPAddress.Parse("192.168.1.10"), 7);
        Assert.Equal(IPAddress.Parse("10.0.0.1"), noSystem.WithoutPinning().RemoteAddress);
    }
}
