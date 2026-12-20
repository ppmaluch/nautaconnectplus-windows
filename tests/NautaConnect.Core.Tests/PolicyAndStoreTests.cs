using System;
using System.IO;
using NautaConnect.Core;
using Xunit;

namespace NautaConnect.Core.Tests;

public class ReconnectPolicyTests
{
    [Fact]
    public void StopsImmediatelyOnWrongCredentialsOrBalance()
    {
        var error = PortalException.LoginRejected("Entre el nombre de usuario y contraseña correctos.");
        Assert.Equal(
            FailureDisposition.Stop("Entre el nombre de usuario y contraseña correctos."),
            ReconnectPolicy.Disposition(error, 1));
    }

    [Fact]
    public void RetriesAlreadyConnectedBrieflyThenStops()
    {
        var error = PortalException.LoginRejected("El usuario ya está conectado.");
        Assert.Equal(FailureDisposition.Retry(TimeSpan.FromSeconds(15)), ReconnectPolicy.Disposition(error, 1));
        Assert.Equal(FailureDisposition.Retry(TimeSpan.FromSeconds(60)), ReconnectPolicy.Disposition(error, 3));
        Assert.Equal(FailureDisposition.Stop("El usuario ya está conectado."), ReconnectPolicy.Disposition(error, 4));
    }

    [Fact]
    public void RetriesTransientErrorsWithCappedBackoff()
    {
        Assert.Equal(FailureDisposition.Retry(TimeSpan.FromSeconds(15)), ReconnectPolicy.Disposition(PortalException.PortalUnreachable(), 1));
        Assert.Equal(FailureDisposition.Retry(TimeSpan.FromSeconds(30)), ReconnectPolicy.Disposition(PortalException.BadResponse(), 2));
        Assert.Equal(FailureDisposition.Retry(TimeSpan.FromSeconds(120)), ReconnectPolicy.Disposition(PortalException.PortalUnreachable(), 4));
        Assert.Equal(FailureDisposition.Retry(TimeSpan.FromSeconds(300)), ReconnectPolicy.Disposition(PortalException.PortalUnreachable(), 6));
        Assert.Equal(FailureDisposition.Retry(TimeSpan.FromSeconds(15)), ReconnectPolicy.Disposition(new IOException("boom"), 1));
    }
}

public class SessionStoreTests
{
    [Fact]
    public void DefaultsAndIntervalValidation()
    {
        var store = new SessionStore(new InMemoryKeyValueStore());
        Assert.False(store.AutoReconnect);
        Assert.Equal(60, store.AutoReconnectIntervalSeconds);
        Assert.Equal(string.Empty, store.Username);
        Assert.Null(store.Session);

        store.AutoReconnect = true;
        store.AutoReconnectIntervalSeconds = 30;
        Assert.True(store.AutoReconnect);
        Assert.Equal(30, store.AutoReconnectIntervalSeconds);

        store.AutoReconnectIntervalSeconds = 999;
        Assert.Equal(60, store.AutoReconnectIntervalSeconds);
    }

    [Fact]
    public void SessionRoundTripsAndClears()
    {
        var store = new SessionStore(new InMemoryKeyValueStore());
        var session = new PortalSession(
            "user@nauta.com.cu",
            "39dd52d464cb68d8e512d64a56f274d9",
            "10.181.141.250",
            "B2F6AAB9A9868BABC0BDA09B7F0E26FF",
            new DateTime(2026, 7, 15, 16, 39, 45, 368, DateTimeKind.Utc));

        store.Session = session;
        PortalSession? restored = store.Session;
        Assert.Equal(session, restored);
        Assert.Equal(DateTimeKind.Utc, restored!.LoginUtc.Kind);

        store.Session = null;
        Assert.Null(store.Session);
    }

    [Fact]
    public void IncompleteOrCorruptSessionIsIgnored()
    {
        var backing = new InMemoryKeyValueStore();
        var store = new SessionStore(backing);
        store.Session = new PortalSession("u", "c", "1.2.3.4", "ABC", DateTime.UtcNow);

        backing.SetString("session.loginUtc", "not a date");
        Assert.Null(store.Session);

        backing.Remove("session.uuid");
        Assert.Null(store.Session);
    }

    [Fact]
    public void LanguageRoundTrips()
    {
        var store = new SessionStore(new InMemoryKeyValueStore());
        store.Language = Language.Spanish;
        Assert.Equal(Language.Spanish, store.Language);
        store.Language = Language.English;
        Assert.Equal(Language.English, store.Language);
    }
}

public class L10nTests
{
    [Fact]
    public void EveryKeyHasBothTranslations()
    {
        foreach (L10nKey key in Enum.GetValues(typeof(L10nKey)))
        {
            foreach (Language language in LanguageExtensions.All)
            {
                Assert.True(L10n.HasTranslation(key, language), $"Missing {language} translation for {key}");
                Assert.False(string.IsNullOrWhiteSpace(L10n.T(key, language)));
            }
        }
    }

    [Fact]
    public void TranslatesPerLanguage()
    {
        Assert.Equal("Connect", L10n.T(L10nKey.Connect, Language.English));
        Assert.Equal("Conectar", L10n.T(L10nKey.Connect, Language.Spanish));
    }
}

public class TimeFormatTests
{
    [Fact]
    public void FormatsElapsed()
    {
        Assert.Equal("0:00:00", TimeFormat.Elapsed(TimeSpan.Zero));
        Assert.Equal("0:00:00", TimeFormat.Elapsed(TimeSpan.FromSeconds(-5)));
        Assert.Equal("1:01:01", TimeFormat.Elapsed(TimeSpan.FromSeconds(3661)));
        Assert.Equal("27:46:39", TimeFormat.Elapsed(TimeSpan.FromSeconds(99999)));
    }

    [Fact]
    public void FormatsCountdown()
    {
        Assert.Equal("4:59", TimeFormat.Countdown(TimeSpan.FromSeconds(298.2)));
        Assert.Equal("1:00:00", TimeFormat.Countdown(TimeSpan.FromSeconds(3600)));
        Assert.Equal("0:00", TimeFormat.Countdown(TimeSpan.FromSeconds(-3)));
    }

    [Theory]
    [InlineData("0", "30", 30)]
    [InlineData("2", "", 120)]
    [InlineData(" 1 ", " 15 ", 75)]
    public void ParsesCustomDuration(string hours, string minutes, int expected)
    {
        Assert.Equal(expected, TimeFormat.ParseCustomDurationMinutes(hours, minutes));
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("", "")]
    [InlineData("-1", "10")]
    [InlineData("abc", "10")]
    [InlineData("1.5", "0")]
    [InlineData("2147483647", "0")]
    [InlineData("99999999999999999999", "0")]
    public void RejectsInvalidCustomDuration(string hours, string minutes)
    {
        Assert.Null(TimeFormat.ParseCustomDurationMinutes(hours, minutes));
    }
}
