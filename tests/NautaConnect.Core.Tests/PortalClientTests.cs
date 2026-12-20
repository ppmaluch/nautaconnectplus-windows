using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using NautaConnect.Core;
using Xunit;

namespace NautaConnect.Core.Tests;

public class PortalClientTests
{
    private sealed class FakeTransport : IPortalTransport
    {
        private readonly Queue<Func<byte[]>> _responses = new();

        public List<(string Method, Uri Url, string? Body)> Requests { get; } = new();

        public FakeTransport Returns(string body)
        {
            _responses.Enqueue(() => Encoding.UTF8.GetBytes(body));
            return this;
        }

        public FakeTransport Throws(Exception error)
        {
            _responses.Enqueue(() => throw error);
            return this;
        }

        public Task<byte[]> SendAsync(string method, Uri url, byte[]? formBody, TimeSpan timeout)
        {
            Requests.Add((method, url, formBody == null ? null : Encoding.UTF8.GetString(formBody)));
            try
            {
                return Task.FromResult(_responses.Dequeue()());
            }
            catch (Exception ex)
            {
                return Task.FromException<byte[]>(ex);
            }
        }
    }

    private static PortalSession SampleSession() =>
        new("user@nauta.com.cu", "csrf123", "10.181.141.250", "B2F6AAB9", DateTime.UtcNow);

    [Fact]
    public async Task LoginPostsTheExactPortalFormAndReturnsSession()
    {
        var transport = new FakeTransport()
            .Returns(PortalParserTests.Fixture("login_page"))
            .Returns(PortalParserTests.Fixture("online_page"));
        var client = new PortalClient(transport);

        PortalSession session = await client.LoginAsync("user@nauta.com.cu", "p@ss+word&1");

        Assert.Equal("user@nauta.com.cu", session.Username);
        Assert.Equal("39dd52d464cb68d8e512d64a56f274d9", session.Csrfhw);
        Assert.Equal("10.181.141.250", session.WlanUserIp);
        Assert.Equal("B2F6AAB9A9868BABC0BDA09B7F0E26FF", session.AttributeUuid);

        Assert.Equal(2, transport.Requests.Count);
        Assert.Equal("GET", transport.Requests[0].Method);
        Assert.Equal("https://secure.etecsa.net:8443/", transport.Requests[0].Url.AbsoluteUri);

        Assert.Equal("POST", transport.Requests[1].Method);
        Assert.Equal("//LoginServlet", transport.Requests[1].Url.PathAndQuery);
        Assert.Equal(
            "wlanuserip=10.181.141.250&wlanacname=&wlanmac=&firsturl=notFound.jsp&ssid=&usertype="
            + "&gotopage=%2Fnauta_etecsa%2FLoginURL%2Fpc_login.jsp"
            + "&successpage=%2Fnauta_etecsa%2FOnlineURL%2Fpc_index.jsp"
            + "&loggerId=20260715163945368%2Buser%40nauta.com.cu&lang=es_ES"
            + "&username=user%40nauta.com.cu&password=p%40ss%2Bword%261"
            + "&CSRFHW=39dd52d464cb68d8e512d64a56f274d9",
            transport.Requests[1].Body);
    }

    [Fact]
    public async Task LoginSurfacesThePortalAlertVerbatim()
    {
        var transport = new FakeTransport()
            .Returns(PortalParserTests.Fixture("login_page"))
            .Returns(PortalParserTests.Fixture("login_failed"));

        var error = await Assert.ThrowsAsync<PortalException>(
            () => new PortalClient(transport).LoginAsync("user@nauta.com.cu", "wrong"));

        Assert.Equal(PortalErrorKind.LoginRejected, error.Kind);
        Assert.Equal("Entre el nombre de usuario y contraseña correctos.", error.Message);
    }

    [Fact]
    public async Task LoginFailsWithMissingTokenAndBadResponse()
    {
        var noTokens = new FakeTransport().Returns("<html>hotel wifi</html>");
        var missing = await Assert.ThrowsAsync<PortalException>(
            () => new PortalClient(noTokens).LoginAsync("u", "p"));
        Assert.Equal(PortalErrorKind.MissingToken, missing.Kind);
        Assert.Single(noTokens.Requests);

        var unexpected = new FakeTransport()
            .Returns(PortalParserTests.Fixture("login_page"))
            .Returns("<html>nothing useful</html>");
        var bad = await Assert.ThrowsAsync<PortalException>(
            () => new PortalClient(unexpected).LoginAsync("u", "p"));
        Assert.Equal(PortalErrorKind.BadResponse, bad.Kind);
    }

    [Fact]
    public async Task TransportFailuresBecomePortalUnreachable()
    {
        var transport = new FakeTransport().Throws(new IOException("no route"));
        var error = await Assert.ThrowsAsync<PortalException>(
            () => new PortalClient(transport).LoginAsync("u", "p"));
        Assert.Equal(PortalErrorKind.PortalUnreachable, error.Kind);
    }

    [Fact]
    public async Task LogoutSendsSessionTokensAndRequiresSuccess()
    {
        var ok = new FakeTransport().Returns("logoutcallback('SUCCESS');");
        await new PortalClient(ok).LogoutAsync(SampleSession());

        Assert.Equal("GET", ok.Requests[0].Method);
        Assert.Equal(
            "/LogoutServlet?ATTRIBUTE_UUID=B2F6AAB9&CSRFHW=csrf123&wlanuserip=10.181.141.250"
            + "&username=user%40nauta.com.cu&remove=1",
            ok.Requests[0].Url.PathAndQuery);

        var failed = new FakeTransport().Returns("logoutcallback('FAILURE');");
        var error = await Assert.ThrowsAsync<PortalException>(
            () => new PortalClient(failed).LogoutAsync(SampleSession()));
        Assert.Equal(PortalErrorKind.LogoutFailed, error.Kind);
    }

    [Fact]
    public async Task RemainingTimePostsQueryAndParsesTime()
    {
        var transport = new FakeTransport().Returns("04:29:37");
        string time = await new PortalClient(transport).RemainingTimeAsync(SampleSession());

        Assert.Equal("04:29:37", time);
        Assert.Equal("POST", transport.Requests[0].Method);
        Assert.Equal("/EtecsaQueryServlet", transport.Requests[0].Url.PathAndQuery);
        Assert.Equal(
            "op=getLeftTime&ATTRIBUTE_UUID=B2F6AAB9&CSRFHW=csrf123&wlanuserip=10.181.141.250"
            + "&username=user%40nauta.com.cu",
            transport.Requests[0].Body);
    }

    [Fact]
    public async Task ValidateSessionDistinguishesActiveExpiredAndUnreachable()
    {
        var active = await new PortalClient(new FakeTransport().Returns("00:10:00")).ValidateSessionAsync(SampleSession());
        Assert.Equal(SessionValidationKind.Active, active.Kind);
        Assert.Equal("00:10:00", active.TimeLeft);

        var expired = await new PortalClient(new FakeTransport().Returns("errorop")).ValidateSessionAsync(SampleSession());
        Assert.Equal(SessionValidationKind.Expired, expired.Kind);

        var unreachable = await new PortalClient(new FakeTransport().Throws(new TimeoutException())).ValidateSessionAsync(SampleSession());
        Assert.Equal(SessionValidationKind.Unreachable, unreachable.Kind);
    }

    [Fact]
    public async Task ReachabilityProbeReflectsTransportOutcome()
    {
        Assert.True(await new PortalClient(new FakeTransport().Returns("<html/>")).IsPortalReachableAsync());
        Assert.False(await new PortalClient(new FakeTransport().Throws(new IOException())).IsPortalReachableAsync());
    }
}

public class WindowsCredentialStoreTests
{
    [Fact]
    public void SavesLoadsAndDeletesPassword()
    {
        string account = "nautaconnect-test-" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.Null(WindowsCredentialStore.LoadPassword(account));
            Assert.True(WindowsCredentialStore.SavePassword(account, "s3cr3t ñ+&"));
            Assert.Equal("s3cr3t ñ+&", WindowsCredentialStore.LoadPassword(account));

            Assert.True(WindowsCredentialStore.SavePassword(account, "replaced"));
            Assert.Equal("replaced", WindowsCredentialStore.LoadPassword(account));
        }
        finally
        {
            WindowsCredentialStore.DeletePassword(account);
        }
        Assert.Null(WindowsCredentialStore.LoadPassword(account));
    }

    [Fact]
    public void RejectsEmptyAccountOrPassword()
    {
        Assert.False(WindowsCredentialStore.SavePassword("", "x"));
        Assert.False(WindowsCredentialStore.SavePassword("nautaconnect-test-empty", ""));
        Assert.Null(WindowsCredentialStore.LoadPassword(""));
    }
}
