using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace NautaConnect.Core;

/// <summary>
/// Minimal DNS A-record lookup sent from a specific local address to a specific
/// server. Used to ask the physical adapter's own DNS for the portal address, so
/// DNS servers injected by a VPN tunnel cannot shadow it.
/// </summary>
internal static class MiniDns
{
    private const int MaxServers = 2;

    public static async Task<IPAddress?> ResolveAsync(
        string host,
        IReadOnlyList<IPAddress> servers,
        IPAddress localAddress,
        TimeSpan timeout)
    {
        int tried = 0;
        foreach (IPAddress server in servers)
        {
            if (server.AddressFamily != AddressFamily.InterNetwork || tried++ >= MaxServers)
            {
                continue;
            }
            IPAddress? result = await QueryAsync(host, server, localAddress, timeout).ConfigureAwait(false);
            if (result != null)
            {
                return result;
            }
        }
        return null;
    }

    private static async Task<IPAddress?> QueryAsync(string host, IPAddress server, IPAddress localAddress, TimeSpan timeout)
    {
        ushort id = NewQueryId();
        byte[] query;
        try
        {
            query = BuildQuery(host, id);
        }
        catch (ArgumentException)
        {
            return null;
        }

        UdpClient? udp = null;
        try
        {
            udp = new UdpClient(new IPEndPoint(localAddress, 0));
            var serverEndpoint = new IPEndPoint(server, 53);
            await udp.SendAsync(query, query.Length, serverEndpoint).ConfigureAwait(false);

            Task<UdpReceiveResult> receive = udp.ReceiveAsync();
            Task finished = await Task.WhenAny(receive, Task.Delay(timeout)).ConfigureAwait(false);
            if (finished != receive)
            {
                // Closing the socket below faults the pending receive; observe it.
                _ = receive.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return null;
            }

            UdpReceiveResult response = await receive.ConfigureAwait(false);
            if (!response.RemoteEndPoint.Address.Equals(server))
            {
                return null;
            }
            List<IPAddress> addresses = ParseARecords(response.Buffer, id);
            return addresses.Count > 0 ? addresses[0] : null;
        }
        catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException || ex is IOException)
        {
            return null;
        }
        finally
        {
            udp?.Close();
        }
    }

    internal static byte[] BuildQuery(string host, ushort id)
    {
        var message = new MemoryStream();
        message.WriteByte((byte)(id >> 8));
        message.WriteByte((byte)id);
        message.WriteByte(0x01); // Recursion desired.
        message.WriteByte(0x00);
        message.WriteByte(0x00); // QDCOUNT = 1
        message.WriteByte(0x01);
        message.Write(new byte[6], 0, 6); // ANCOUNT, NSCOUNT, ARCOUNT = 0

        foreach (string label in host.TrimEnd('.').Split('.'))
        {
            byte[] bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length == 0 || bytes.Length > 63)
            {
                throw new ArgumentException("Invalid host name.", nameof(host));
            }
            message.WriteByte((byte)bytes.Length);
            message.Write(bytes, 0, bytes.Length);
        }
        message.WriteByte(0x00);
        message.WriteByte(0x00); // QTYPE = A
        message.WriteByte(0x01);
        message.WriteByte(0x00); // QCLASS = IN
        message.WriteByte(0x01);
        return message.ToArray();
    }

    /// <summary>IPv4 addresses from a DNS response; empty when it is an error, malformed, or not ours.</summary>
    internal static List<IPAddress> ParseARecords(byte[] response, ushort expectedId)
    {
        var addresses = new List<IPAddress>();
        if (response == null || response.Length < 12)
        {
            return addresses;
        }

        int id = (response[0] << 8) | response[1];
        bool isResponse = (response[2] & 0x80) != 0;
        int responseCode = response[3] & 0x0F;
        if (id != expectedId || !isResponse || responseCode != 0)
        {
            return addresses;
        }

        int questionCount = (response[4] << 8) | response[5];
        int answerCount = (response[6] << 8) | response[7];
        int position = 12;

        for (int i = 0; i < questionCount; i++)
        {
            if (!TrySkipName(response, ref position) || position + 4 > response.Length)
            {
                return addresses;
            }
            position += 4; // QTYPE + QCLASS
        }

        for (int i = 0; i < answerCount; i++)
        {
            if (!TrySkipName(response, ref position) || position + 10 > response.Length)
            {
                return addresses;
            }
            int type = (response[position] << 8) | response[position + 1];
            int dataLength = (response[position + 8] << 8) | response[position + 9];
            position += 10;
            if (position + dataLength > response.Length)
            {
                return addresses;
            }
            if (type == 1 && dataLength == 4)
            {
                addresses.Add(new IPAddress(new[]
                {
                    response[position], response[position + 1], response[position + 2], response[position + 3],
                }));
            }
            position += dataLength;
        }
        return addresses;
    }

    private static bool TrySkipName(byte[] data, ref int position)
    {
        while (position < data.Length)
        {
            int length = data[position];
            if ((length & 0xC0) == 0xC0)
            {
                // Compression pointer: two bytes, and it always ends the name.
                position += 2;
                return position <= data.Length;
            }
            if (length == 0)
            {
                position += 1;
                return true;
            }
            position += 1 + length;
        }
        return false;
    }

    private static ushort NewQueryId()
    {
        var bytes = new byte[2];
        using (var random = RandomNumberGenerator.Create())
        {
            random.GetBytes(bytes);
        }
        return (ushort)((bytes[0] << 8) | bytes[1]);
    }
}
