using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace NautaConnect.Core;

internal sealed class WireResponse
{
    public WireResponse(int statusCode, List<KeyValuePair<string, string>> headers, byte[] body)
    {
        StatusCode = statusCode;
        Headers = headers;
        Body = body;
    }

    public int StatusCode { get; }
    public List<KeyValuePair<string, string>> Headers { get; }
    public byte[] Body { get; }

    public string? FirstHeader(string name) =>
        Headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase))
            .Select(h => h.Value)
            .FirstOrDefault();

    public List<string> HeaderValues(string name) =>
        Headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase))
            .Select(h => h.Value)
            .ToList();
}

internal enum ChunkedStatus
{
    Complete,
    Incomplete,
    Malformed,
}

/// <summary>
/// Wire-level HTTP/1.1 request serialization and response parsing. The portal is
/// reached over a raw TLS socket (see <see cref="DirectPortalTransport"/>), so the
/// small subset of HTTP the portal speaks is handled here.
/// </summary>
internal static class HttpWireCodec
{
    private static readonly byte[] Crlf = { 13, 10 };
    private static readonly byte[] CrlfCrlf = { 13, 10, 13, 10 };
    private static readonly byte[] LfLf = { 10, 10 };

    public static byte[] SerializeRequest(
        string method,
        Uri url,
        IEnumerable<KeyValuePair<string, string>> headers,
        byte[]? body = null)
    {
        // PathAndQuery keeps the portal's intentional double slash in //LoginServlet.
        string target = url.PathAndQuery;
        if (target.Length == 0)
        {
            target = "/";
        }

        var text = new StringBuilder();
        text.Append(method).Append(' ').Append(target).Append(" HTTP/1.1\r\n");
        foreach (KeyValuePair<string, string> header in headers)
        {
            text.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        }
        if (body != null)
        {
            text.Append("Content-Length: ").Append(body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }
        text.Append("\r\n");

        byte[] head = Encoding.UTF8.GetBytes(text.ToString());
        if (body == null)
        {
            return head;
        }

        var data = new byte[head.Length + body.Length];
        Buffer.BlockCopy(head, 0, data, 0, head.Length);
        Buffer.BlockCopy(body, 0, data, head.Length, body.Length);
        return data;
    }

    public static bool TrySplitHeaderAndBody(byte[] buffer, out int headerLength, out int bodyStart)
    {
        int index = IndexOf(buffer, CrlfCrlf, 0);
        if (index >= 0)
        {
            headerLength = index;
            bodyStart = index + CrlfCrlf.Length;
            return true;
        }

        index = IndexOf(buffer, LfLf, 0);
        if (index >= 0)
        {
            headerLength = index;
            bodyStart = index + LfLf.Length;
            return true;
        }

        headerLength = 0;
        bodyStart = 0;
        return false;
    }

    public static bool TryParseHeaderBlock(
        byte[] buffer,
        int headerLength,
        out int statusCode,
        out List<KeyValuePair<string, string>> headers)
    {
        statusCode = 0;
        headers = new List<KeyValuePair<string, string>>();

        string raw = Encoding.UTF8.GetString(buffer, 0, headerLength);
        string[] lines = raw.Replace("\r\n", "\n").Split('\n');
        if (lines.Length == 0)
        {
            return false;
        }

        string[] parts = lines[0].Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2
            || !parts[0].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out statusCode))
        {
            return false;
        }

        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (line.Length == 0 || colon < 0)
            {
                continue;
            }
            string name = line.Substring(0, colon).Trim();
            string value = line.Substring(colon + 1).Trim();
            if (name.Length > 0)
            {
                headers.Add(new KeyValuePair<string, string>(name, value));
            }
        }
        return true;
    }

    public static bool IsResponseComplete(byte[] buffer, int bodyStart, List<KeyValuePair<string, string>> headers)
    {
        if (IsChunked(headers))
        {
            return DecodeChunked(buffer, bodyStart, out _) == ChunkedStatus.Complete;
        }
        int? length = ContentLength(headers);
        if (length.HasValue)
        {
            return buffer.Length - bodyStart >= length.Value;
        }
        // No framing information: the response ends when the server closes the connection.
        return false;
    }

    public static WireResponse? ParseResponse(byte[] buffer)
    {
        if (!TrySplitHeaderAndBody(buffer, out int headerLength, out int bodyStart)
            || !TryParseHeaderBlock(buffer, headerLength, out int statusCode, out var headers))
        {
            return null;
        }

        byte[] body;
        if (IsChunked(headers))
        {
            if (DecodeChunked(buffer, bodyStart, out body) != ChunkedStatus.Complete)
            {
                return null;
            }
        }
        else
        {
            int available = buffer.Length - bodyStart;
            int? length = ContentLength(headers);
            if (length.HasValue && available < length.Value)
            {
                return null;
            }
            int take = length ?? available;
            body = new byte[take];
            Buffer.BlockCopy(buffer, bodyStart, body, 0, take);
        }

        return new WireResponse(statusCode, headers, body);
    }

    public static ChunkedStatus DecodeChunked(byte[] data, int start, out byte[] output)
    {
        output = Array.Empty<byte>();
        var decoded = new MemoryStream();
        int index = start;

        while (index < data.Length)
        {
            int lineEnd = IndexOf(data, Crlf, index);
            if (lineEnd < 0)
            {
                return ChunkedStatus.Incomplete;
            }

            string sizeLine = Encoding.ASCII.GetString(data, index, lineEnd - index);
            string hexPart = sizeLine.Split(';')[0].Trim();
            if (!int.TryParse(hexPart, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int chunkSize)
                || chunkSize < 0)
            {
                return ChunkedStatus.Malformed;
            }

            index = lineEnd + Crlf.Length;
            if (chunkSize == 0)
            {
                // Either the terminating empty line, or optional trailer headers ending in one.
                if (StartsWith(data, index, Crlf) || IndexOf(data, CrlfCrlf, index) >= 0)
                {
                    output = decoded.ToArray();
                    return ChunkedStatus.Complete;
                }
                return ChunkedStatus.Incomplete;
            }

            if ((long)data.Length - index < (long)chunkSize + Crlf.Length)
            {
                return ChunkedStatus.Incomplete;
            }
            decoded.Write(data, index, chunkSize);

            int chunkEnd = index + chunkSize;
            if (data[chunkEnd] != 13 || data[chunkEnd + 1] != 10)
            {
                return ChunkedStatus.Malformed;
            }
            index = chunkEnd + Crlf.Length;
        }

        return ChunkedStatus.Incomplete;
    }

    public static Dictionary<string, string> ParseCookies(IEnumerable<string> setCookieValues)
    {
        var cookies = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string header in setCookieValues)
        {
            string pair = header.Split(new[] { ';' }, 2)[0];
            int eq = pair.IndexOf('=');
            if (eq < 0)
            {
                continue;
            }
            string name = pair.Substring(0, eq).Trim();
            string value = pair.Substring(eq + 1).Trim();
            if (name.Length > 0)
            {
                cookies[name] = value;
            }
        }
        return cookies;
    }

    private static bool IsChunked(List<KeyValuePair<string, string>> headers) =>
        headers.Any(h =>
            string.Equals(h.Key, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
            && h.Value.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0);

    private static int? ContentLength(List<KeyValuePair<string, string>> headers)
    {
        foreach (KeyValuePair<string, string> header in headers)
        {
            if (!string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (int.TryParse(header.Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int length))
            {
                return length;
            }
            return null;
        }
        return null;
    }

    private static int IndexOf(byte[] haystack, byte[] needle, int start)
    {
        for (int i = Math.Max(0, start); i <= haystack.Length - needle.Length; i++)
        {
            if (StartsWith(haystack, i, needle))
            {
                return i;
            }
        }
        return -1;
    }

    private static bool StartsWith(byte[] haystack, int offset, byte[] needle)
    {
        if (offset < 0 || haystack.Length - offset < needle.Length)
        {
            return false;
        }
        for (int j = 0; j < needle.Length; j++)
        {
            if (haystack[offset + j] != needle[j])
            {
                return false;
            }
        }
        return true;
    }
}
