using System;
using System.Collections.Generic;
using System.Text;
using NautaConnect.Core;
using Xunit;

namespace NautaConnect.Core.Tests;

public class HttpWireCodecTests
{
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void SerializesDoubleSlashLoginPostRequest()
    {
        byte[] body = Bytes("username=user%40nauta.com.cu");
        byte[] data = HttpWireCodec.SerializeRequest(
            "POST",
            new Uri("https://secure.etecsa.net:8443//LoginServlet"),
            new List<KeyValuePair<string, string>>
            {
                new("Host", "secure.etecsa.net:8443"),
                new("Content-Type", "application/x-www-form-urlencoded"),
            },
            body);

        string text = Encoding.UTF8.GetString(data);
        Assert.StartsWith("POST //LoginServlet HTTP/1.1\r\n", text);
        Assert.Contains("Host: secure.etecsa.net:8443\r\n", text);
        Assert.Contains("Content-Length: " + body.Length + "\r\n", text);
        Assert.EndsWith("\r\n\r\nusername=user%40nauta.com.cu", text);
    }

    [Fact]
    public void SerializesGetWithQueryAndNoContentLength()
    {
        byte[] data = HttpWireCodec.SerializeRequest(
            "GET",
            new Uri("https://secure.etecsa.net:8443/LogoutServlet?username=user%40nauta.com.cu&remove=1"),
            new List<KeyValuePair<string, string>> { new("Host", "secure.etecsa.net:8443") });

        string text = Encoding.UTF8.GetString(data);
        Assert.StartsWith("GET /LogoutServlet?username=user%40nauta.com.cu&remove=1 HTTP/1.1\r\n", text);
        Assert.DoesNotContain("Content-Length", text);
        Assert.EndsWith("\r\n\r\n", text);
    }

    [Fact]
    public void ParsesContentLengthResponseAndCookies()
    {
        WireResponse? response = HttpWireCodec.ParseResponse(Bytes(
            "HTTP/1.1 200 OK\r\n" +
            "Set-Cookie: JSESSIONID=ABC123; Path=/; Secure; HttpOnly\r\n" +
            "Content-Length: 5\r\n" +
            "\r\n" +
            "helloEXTRA"));

        Assert.NotNull(response);
        Assert.Equal(200, response!.StatusCode);
        Assert.Equal("hello", Encoding.UTF8.GetString(response.Body));

        Dictionary<string, string> cookies = HttpWireCodec.ParseCookies(response.HeaderValues("set-cookie"));
        Assert.Equal("ABC123", Assert.Single(cookies).Value);
        Assert.True(cookies.ContainsKey("JSESSIONID"));
    }

    [Fact]
    public void DecodesChunkedResponse()
    {
        WireResponse? response = HttpWireCodec.ParseResponse(Bytes(
            "HTTP/1.1 200 OK\r\n" +
            "Transfer-Encoding: chunked\r\n" +
            "\r\n" +
            "5\r\nhello\r\n" +
            "6\r\n world\r\n" +
            "0\r\n\r\n"));

        Assert.NotNull(response);
        Assert.Equal("hello world", Encoding.UTF8.GetString(response!.Body));
    }

    [Fact]
    public void DetectsIncompleteChunkedResponse()
    {
        byte[] partial = Bytes(
            "HTTP/1.1 200 OK\r\n" +
            "Transfer-Encoding: chunked\r\n" +
            "\r\n" +
            "5\r\nhello\r\n");

        Assert.True(HttpWireCodec.TrySplitHeaderAndBody(partial, out int headerLength, out int bodyStart));
        Assert.True(HttpWireCodec.TryParseHeaderBlock(partial, headerLength, out int status, out var headers));
        Assert.Equal(200, status);
        Assert.False(HttpWireCodec.IsResponseComplete(partial, bodyStart, headers));
        Assert.Null(HttpWireCodec.ParseResponse(partial));
    }

    [Fact]
    public void RejectsMalformedChunkSize()
    {
        byte[] data = Bytes("zz\r\nhello\r\n0\r\n\r\n");
        Assert.Equal(ChunkedStatus.Malformed, HttpWireCodec.DecodeChunked(data, 0, out _));
    }

    [Fact]
    public void ResponseWithoutFramingUsesEverythingReceived()
    {
        byte[] raw = Bytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nbody until close");

        Assert.True(HttpWireCodec.TrySplitHeaderAndBody(raw, out int headerLength, out int bodyStart));
        Assert.True(HttpWireCodec.TryParseHeaderBlock(raw, headerLength, out _, out var headers));
        Assert.False(HttpWireCodec.IsResponseComplete(raw, bodyStart, headers));
        Assert.Equal("body until close", Encoding.UTF8.GetString(HttpWireCodec.ParseResponse(raw)!.Body));
    }

    [Fact]
    public void ShortContentLengthBodyIsNotAResponseYet()
    {
        Assert.Null(HttpWireCodec.ParseResponse(Bytes("HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\nabc")));
    }

    [Fact]
    public void RejectsGarbageStatusLine()
    {
        Assert.Null(HttpWireCodec.ParseResponse(Bytes("not http\r\n\r\n")));
    }
}
