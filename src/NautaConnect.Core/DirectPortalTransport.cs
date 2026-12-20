using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading.Tasks;

namespace NautaConnect.Core;

/// <summary>Sends one HTTP request to the portal and returns the response body.</summary>
internal interface IPortalTransport
{
    Task<byte[]> SendAsync(string method, Uri url, byte[]? formBody, TimeSpan timeout);
}

/// <summary>Where to connect for one request, and which local adapter to pin it to.</summary>
internal sealed class PortalRoute
{
    public PortalRoute(IPAddress remoteAddress, IPAddress? localAddress, int interfaceIndex, IPAddress? systemAddress = null)
    {
        RemoteAddress = remoteAddress;
        LocalAddress = localAddress;
        InterfaceIndex = interfaceIndex;
        SystemAddress = systemAddress;
    }

    public IPAddress RemoteAddress { get; }

    /// <summary>Null when the system route is used as-is (no VPN in the way).</summary>
    public IPAddress? LocalAddress { get; }
    public int InterfaceIndex { get; }

    /// <summary>Address from the system resolver, used if the pinned route is refused.</summary>
    public IPAddress? SystemAddress { get; }

    public bool IsPinned => LocalAddress != null;

    public PortalRoute WithoutPinning() => new(SystemAddress ?? RemoteAddress, null, 0);
}

/// <summary>
/// HTTPS over a raw socket. Two reasons not to use the framework HTTP stack:
/// a raw socket never goes through system HTTP/SOCKS proxies (V2Ray, Clash,
/// Shadowsocks), and it can be bound to the physical adapter so portal traffic
/// stays off a VPN tunnel. TLS server name and certificate validation still use
/// the portal host name; validation is never disabled.
/// </summary>
internal sealed class DirectPortalTransport : IPortalTransport
{
    private const string UserAgent = "NautaConnectPlus-Windows/1.0";
    private const string AcceptHeader = "text/html,application/xhtml+xml,*/*";
    private const int MaxRedirects = 5;
    private const int MaxResponseBytes = 8 * 1024 * 1024;
    private const int IpUnicastIf = 31; // IP_UNICAST_IF socket option.
    private static readonly IPAddress RouteProbeAddress = IPAddress.Parse("1.1.1.1");

    private readonly object _cookieLock = new();
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    public async Task<byte[]> SendAsync(string method, Uri url, byte[]? formBody, TimeSpan timeout)
    {
        string currentMethod = method;
        Uri currentUrl = url;
        byte[]? currentBody = formBody;

        for (int i = 0; i < MaxRedirects; i++)
        {
            WireResponse response = await SendOnceAsync(currentMethod, currentUrl, currentBody, timeout).ConfigureAwait(false);

            lock (_cookieLock)
            {
                foreach (KeyValuePair<string, string> cookie in HttpWireCodec.ParseCookies(response.HeaderValues("Set-Cookie")))
                {
                    _cookies[cookie.Key] = cookie.Value;
                }
            }

            string? location = response.FirstHeader("Location");
            if (response.StatusCode >= 301 && response.StatusCode <= 308
                && location != null
                && Uri.TryCreate(currentUrl, location, out Uri? nextUrl)
                && nextUrl.Scheme == Uri.UriSchemeHttps
                && string.Equals(nextUrl.Host, currentUrl.Host, StringComparison.OrdinalIgnoreCase)
                && nextUrl.Port == currentUrl.Port)
            {
                if (response.StatusCode == 301 || response.StatusCode == 302 || response.StatusCode == 303)
                {
                    currentMethod = "GET";
                    currentBody = null;
                }
                currentUrl = nextUrl;
                continue;
            }

            return response.Body;
        }

        throw new IOException("Too many redirects from the portal.");
    }

    private async Task<WireResponse> SendOnceAsync(string method, Uri url, byte[]? body, TimeSpan timeout)
    {
        byte[] payload = BuildPayload(method, url, body);
        TimeSpan dnsTimeout = timeout < TimeSpan.FromSeconds(3) ? timeout : TimeSpan.FromSeconds(3);
        PortalRoute route = await ResolveRouteAsync(url.Host, dnsTimeout).ConfigureAwait(false);

        try
        {
            return await ExchangeWithTimeoutAsync(route, url, payload, timeout).ConfigureAwait(false);
        }
        catch (SocketException ex) when (route.IsPinned && IsLocalRefusal(ex.SocketErrorCode))
        {
            // A local firewall (for example a VPN kill switch) refused the pinned socket
            // before anything left the machine; let the system route try instead.
            return await ExchangeWithTimeoutAsync(route.WithoutPinning(), url, payload, timeout).ConfigureAwait(false);
        }
    }

    internal static bool IsLocalRefusal(SocketError error) =>
        error == SocketError.AccessDenied
        || error == SocketError.NetworkUnreachable
        || error == SocketError.HostUnreachable
        || error == SocketError.AddressNotAvailable;

    private static async Task<WireResponse> ExchangeWithTimeoutAsync(PortalRoute route, Uri url, byte[] payload, TimeSpan timeout)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            Task<WireResponse> exchange = ExchangeAsync(socket, route, url, payload);
            Task finished = await Task.WhenAny(exchange, Task.Delay(timeout)).ConfigureAwait(false);
            if (finished != exchange)
            {
                // Disposing the socket (finally) aborts the pending I/O; observe its fault.
                _ = exchange.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException("The portal did not answer in time.");
            }
            return await exchange.ConfigureAwait(false);
        }
        finally
        {
            socket.Dispose();
        }
    }

    private byte[] BuildPayload(string method, Uri url, byte[]? body)
    {
        string hostHeader = url.IsDefaultPort ? url.Host : url.Host + ":" + url.Port;
        var headers = new List<KeyValuePair<string, string>>
        {
            new("Host", hostHeader),
            new("User-Agent", UserAgent),
            new("Accept", AcceptHeader),
            new("Accept-Encoding", "identity"),
            new("Connection", "close"),
        };

        lock (_cookieLock)
        {
            if (_cookies.Count > 0)
            {
                string cookieValue = string.Join(
                    "; ",
                    _cookies.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Key + "=" + c.Value));
                headers.Add(new KeyValuePair<string, string>("Cookie", cookieValue));
            }
        }
        if (body != null)
        {
            headers.Add(new KeyValuePair<string, string>("Content-Type", "application/x-www-form-urlencoded"));
        }

        return HttpWireCodec.SerializeRequest(method, url, headers, body);
    }

    private static async Task<WireResponse> ExchangeAsync(Socket socket, PortalRoute route, Uri url, byte[] payload)
    {
        if (route.LocalAddress != null)
        {
            socket.Bind(new IPEndPoint(route.LocalAddress, 0));
            TryPinToInterface(socket, route.InterfaceIndex);
        }

        await socket.ConnectAsync(route.RemoteAddress, url.Port).ConfigureAwait(false);

        using var network = new NetworkStream(socket, ownsSocket: false);
        using var tls = new SslStream(network, leaveInnerStreamOpen: false);
        // SslProtocols.None lets Windows pick the protocol versions. Revocation checking stays
        // off because CRL/OCSP servers are unreachable before the portal login succeeds.
        await tls.AuthenticateAsClientAsync(url.Host, null, SslProtocols.None, false).ConfigureAwait(false);

        await tls.WriteAsync(payload, 0, payload.Length).ConfigureAwait(false);
        await tls.FlushAsync().ConfigureAwait(false);

        var received = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            int read;
            try
            {
                read = await tls.ReadAsync(chunk, 0, chunk.Length).ConfigureAwait(false);
            }
            catch (IOException) when (received.Length > 0)
            {
                // Some servers drop the connection without a TLS close; use what arrived.
                read = 0;
            }

            if (read > 0)
            {
                received.Write(chunk, 0, read);
                if (received.Length > MaxResponseBytes)
                {
                    throw new IOException("The portal response is too large.");
                }

                byte[] soFar = received.ToArray();
                if (HttpWireCodec.TrySplitHeaderAndBody(soFar, out int headerLength, out int bodyStart)
                    && HttpWireCodec.TryParseHeaderBlock(soFar, headerLength, out _, out var headers)
                    && HttpWireCodec.IsResponseComplete(soFar, bodyStart, headers))
                {
                    WireResponse? complete = HttpWireCodec.ParseResponse(soFar);
                    if (complete != null)
                    {
                        return complete;
                    }
                }
                continue;
            }

            return HttpWireCodec.ParseResponse(received.ToArray())
                ?? throw new IOException("Invalid HTTP response from the portal.");
        }
    }

    /// <summary>
    /// Finds the portal address and decides whether to pin the connection to a
    /// physical adapter. Without a VPN this is a plain system DNS lookup.
    /// </summary>
    private static async Task<PortalRoute> ResolveRouteAsync(string host, TimeSpan dnsTimeout)
    {
        if (IPAddress.TryParse(host, out IPAddress? literal))
        {
            return new PortalRoute(literal, null, 0);
        }

        IPAddress? systemAddress = await SystemResolveAsync(host, dnsTimeout).ConfigureAwait(false);
        List<AdapterInfo> adapters = NetworkSnapshot.Capture();
        int? bestIndex = NetworkSnapshot.BestInterfaceIndex(systemAddress ?? RouteProbeAddress);
        AdapterInfo? bypass = InterfaceSelector.ChooseBypass(adapters, bestIndex);

        if (bypass?.IPv4 == null)
        {
            if (systemAddress == null)
            {
                throw new IOException("Could not resolve the portal host name.");
            }
            return new PortalRoute(systemAddress, null, 0);
        }

        // Ask the physical adapter's own DNS first: inside a tunnel the system resolver
        // talks to the VPN's DNS, which may not know (or may shadow) the portal address.
        IPAddress? scopedAddress = await MiniDns.ResolveAsync(host, bypass.DnsServers, bypass.IPv4, dnsTimeout).ConfigureAwait(false);
        IPAddress? remote = scopedAddress ?? systemAddress;
        if (remote == null)
        {
            throw new IOException("Could not resolve the portal host name.");
        }
        return new PortalRoute(remote, bypass.IPv4, bypass.Index, systemAddress);
    }

    private static async Task<IPAddress?> SystemResolveAsync(string host, TimeSpan timeout)
    {
        try
        {
            Task<IPAddress[]> lookup = Dns.GetHostAddressesAsync(host);
            Task finished = await Task.WhenAny(lookup, Task.Delay(timeout)).ConfigureAwait(false);
            if (finished != lookup)
            {
                _ = lookup.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return null;
            }
            IPAddress[] addresses = await lookup.ConfigureAwait(false);
            return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        }
        catch (Exception ex) when (ex is SocketException || ex is ArgumentException)
        {
            return null;
        }
    }

    private static void TryPinToInterface(Socket socket, int interfaceIndex)
    {
        try
        {
            // Binding to the adapter's address already constrains the route on Windows;
            // IP_UNICAST_IF makes it explicit. For IPv4 the index is in network byte order.
            socket.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)IpUnicastIf, IPAddress.HostToNetworkOrder(interfaceIndex));
        }
        catch (SocketException)
        {
            // Best effort: the bind above is still in place.
        }
    }
}
