using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NautaConnect.Core;
using Xunit;

namespace NautaConnect.Core.Tests;

public class PortalParserTests
{
    internal static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".html"), Encoding.UTF8);

    [Fact]
    public void ParsesLoginPageTokens()
    {
        string html = Fixture("login_page");
        Assert.Equal("39dd52d464cb68d8e512d64a56f274d9", PortalParser.HiddenInputValue("CSRFHW", html));
        Assert.Equal("10.181.141.250", PortalParser.HiddenInputValue("wlanuserip", html));
        Assert.Equal("20260715163945368", PortalParser.HiddenInputValue("loggerId", html));
    }

    [Fact]
    public void MissingInputReturnsNull()
    {
        Assert.Null(PortalParser.HiddenInputValue("doesNotExist", Fixture("login_page")));
    }

    [Fact]
    public void ParsesAttributeUuidFromOnlinePage()
    {
        Assert.Equal("B2F6AAB9A9868BABC0BDA09B7F0E26FF", PortalParser.AttributeUuid(Fixture("online_page")));
    }

    [Fact]
    public void LoginPageHasNoAttributeUuid()
    {
        Assert.Null(PortalParser.AttributeUuid(Fixture("login_page")));
    }

    [Fact]
    public void ParsesAlertMessageFromFailedLogin()
    {
        Assert.Equal(
            "Entre el nombre de usuario y contraseña correctos.",
            PortalParser.AlertMessage(Fixture("login_failed")));
    }

    [Fact]
    public void ParsesTimeString()
    {
        Assert.Equal("04:29:37", PortalParser.TimeString("04:29:37"));
        Assert.Equal("123:00:05", PortalParser.TimeString("<div>123:00:05</div>"));
        Assert.Null(PortalParser.TimeString("errorop"));
    }

    [Fact]
    public void FormEncodingEscapesReservedCharacters()
    {
        string encoded = PortalClient.EncodeForm(new List<KeyValuePair<string, string>>
        {
            new("username", "user@nauta.com.cu"),
            new("loggerId", "20260715163945368+user@nauta.com.cu"),
            new("password", "a b&c=d*é"),
        });

        Assert.Equal(
            "username=user%40nauta.com.cu&loggerId=20260715163945368%2Buser%40nauta.com.cu&password=a%20b%26c%3Dd*%C3%A9",
            encoded);
    }
}
