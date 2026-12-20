using System;

namespace NautaConnect.Core;

/// <summary>A live (or restorable) portal session. Everything needed to log out later.</summary>
public sealed class PortalSession : IEquatable<PortalSession>
{
    public PortalSession(string username, string csrfhw, string wlanUserIp, string attributeUuid, DateTime loginUtc)
    {
        Username = username;
        Csrfhw = csrfhw;
        WlanUserIp = wlanUserIp;
        AttributeUuid = attributeUuid;
        LoginUtc = loginUtc;
    }

    public string Username { get; }
    public string Csrfhw { get; }
    public string WlanUserIp { get; }
    public string AttributeUuid { get; }
    public DateTime LoginUtc { get; }

    public TimeSpan Elapsed => DateTime.UtcNow - LoginUtc;

    public bool Equals(PortalSession? other) =>
        other is not null
        && Username == other.Username
        && Csrfhw == other.Csrfhw
        && WlanUserIp == other.WlanUserIp
        && AttributeUuid == other.AttributeUuid
        && LoginUtc == other.LoginUtc;

    public override bool Equals(object? obj) => Equals(obj as PortalSession);

    public override int GetHashCode() => AttributeUuid.GetHashCode() ^ LoginUtc.GetHashCode();
}

public enum PortalErrorKind
{
    PortalUnreachable,
    MissingToken,
    LoginRejected,
    LogoutFailed,
    BadResponse,
}

public sealed class PortalException : Exception
{
    private PortalException(PortalErrorKind kind, string message, Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
    }

    public PortalErrorKind Kind { get; }

    public static PortalException PortalUnreachable(Exception? inner = null) =>
        new(PortalErrorKind.PortalUnreachable, L10n.T(L10nKey.ErrorPortalUnreachable), inner);

    public static PortalException MissingToken(string name) =>
        new(PortalErrorKind.MissingToken, string.Format(L10n.T(L10nKey.ErrorMissingToken), name));

    /// <summary>The message is the portal's own alert text, surfaced verbatim.</summary>
    public static PortalException LoginRejected(string portalMessage) =>
        new(PortalErrorKind.LoginRejected, portalMessage);

    public static PortalException LogoutFailed() =>
        new(PortalErrorKind.LogoutFailed, L10n.T(L10nKey.ErrorLogoutFailed));

    public static PortalException BadResponse() =>
        new(PortalErrorKind.BadResponse, L10n.T(L10nKey.ErrorBadResponse));
}

public enum SessionValidationKind
{
    Active,
    Expired,
    Unreachable,
}

/// <summary>Result of probing whether a persisted session is still active on the portal.</summary>
public readonly struct SessionValidation
{
    private SessionValidation(SessionValidationKind kind, string? timeLeft)
    {
        Kind = kind;
        TimeLeft = timeLeft;
    }

    public SessionValidationKind Kind { get; }
    public string? TimeLeft { get; }

    public static SessionValidation Active(string timeLeft) => new(SessionValidationKind.Active, timeLeft);
    public static SessionValidation Expired => new(SessionValidationKind.Expired, null);
    public static SessionValidation Unreachable => new(SessionValidationKind.Unreachable, null);
}

/// <summary>Tokens scraped from the captive portal login page.</summary>
public sealed class LoginPage
{
    public LoginPage(string csrfhw, string wlanUserIp, string loggerId)
    {
        Csrfhw = csrfhw;
        WlanUserIp = wlanUserIp;
        LoggerId = loggerId;
    }

    public string Csrfhw { get; }
    public string WlanUserIp { get; }
    public string LoggerId { get; }
}
