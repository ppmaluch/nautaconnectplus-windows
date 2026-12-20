using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NautaConnect.Core;

/// <summary>
/// Client for the ETECSA captive portal at secure.etecsa.net:8443.
///
/// The flow mirrors what the official web form does:
///   GET / → tokens, POST //LoginServlet → ATTRIBUTE_UUID,
///   GET /LogoutServlet → "SUCCESS", POST /EtecsaQueryServlet → "HH:MM:SS".
/// </summary>
public sealed class PortalClient
{
    public const string BaseUrl = "https://secure.etecsa.net:8443";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    private readonly IPortalTransport _transport;

    public PortalClient()
        : this(new DirectPortalTransport())
    {
    }

    internal PortalClient(IPortalTransport transport)
    {
        _transport = transport;
    }

    /// <summary>Quick reachability probe. The portal only answers from inside an ETECSA network.</summary>
    public async Task<bool> IsPortalReachableAsync()
    {
        try
        {
            await _transport.SendAsync("GET", new Uri(BaseUrl), null, ProbeTimeout).ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>GET / and scrape CSRFHW, wlanuserip and loggerId from the login form.</summary>
    public async Task<LoginPage> FetchLoginPageAsync()
    {
        string html = await GetAsync(new Uri(BaseUrl)).ConfigureAwait(false);

        string csrfhw = PortalParser.HiddenInputValue("CSRFHW", html)
            ?? throw PortalException.MissingToken("CSRFHW");
        string ip = PortalParser.HiddenInputValue("wlanuserip", html)
            ?? throw PortalException.MissingToken("wlanuserip");
        string loggerId = PortalParser.HiddenInputValue("loggerId", html) ?? string.Empty;
        return new LoginPage(csrfhw, ip, loggerId);
    }

    /// <summary>Full login: fetch tokens, POST credentials, extract ATTRIBUTE_UUID.</summary>
    public async Task<PortalSession> LoginAsync(string username, string password)
    {
        LoginPage page = await FetchLoginPageAsync().ConfigureAwait(false);

        // The double slash in //LoginServlet matches the portal form action exactly.
        var url = new Uri(BaseUrl + "//LoginServlet");
        var form = new List<KeyValuePair<string, string>>
        {
            new("wlanuserip", page.WlanUserIp),
            new("wlanacname", ""),
            new("wlanmac", ""),
            new("firsturl", "notFound.jsp"),
            new("ssid", ""),
            new("usertype", ""),
            new("gotopage", "/nauta_etecsa/LoginURL/pc_login.jsp"),
            new("successpage", "/nauta_etecsa/OnlineURL/pc_index.jsp"),
            new("loggerId", page.LoggerId + "+" + username),
            new("lang", "es_ES"),
            new("username", username),
            new("password", password),
            new("CSRFHW", page.Csrfhw),
        };

        string body = await PostAsync(url, form).ConfigureAwait(false);

        string? uuid = PortalParser.AttributeUuid(body);
        if (uuid != null)
        {
            return new PortalSession(username, page.Csrfhw, page.WlanUserIp, uuid, DateTime.UtcNow);
        }

        string? message = PortalParser.AlertMessage(body);
        if (message != null)
        {
            throw PortalException.LoginRejected(message);
        }
        throw PortalException.BadResponse();
    }

    /// <summary>Ends the session. The portal answers logoutcallback('SUCCESS') on success.</summary>
    public async Task LogoutAsync(PortalSession session)
    {
        string query = EncodeForm(new List<KeyValuePair<string, string>>
        {
            new("ATTRIBUTE_UUID", session.AttributeUuid),
            new("CSRFHW", session.Csrfhw),
            new("wlanuserip", session.WlanUserIp),
            new("username", session.Username),
            new("remove", "1"),
        });

        string body = await GetAsync(new Uri(BaseUrl + "/LogoutServlet?" + query)).ConfigureAwait(false);
        if (body.IndexOf("SUCCESS", StringComparison.OrdinalIgnoreCase) < 0)
        {
            throw PortalException.LogoutFailed();
        }
    }

    /// <summary>Remaining account time as "HH:MM:SS".</summary>
    public async Task<string> RemainingTimeAsync(PortalSession session)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("op", "getLeftTime"),
            new("ATTRIBUTE_UUID", session.AttributeUuid),
            new("CSRFHW", session.Csrfhw),
            new("wlanuserip", session.WlanUserIp),
            new("username", session.Username),
        };

        string body = await PostAsync(new Uri(BaseUrl + "/EtecsaQueryServlet"), form).ConfigureAwait(false);
        return PortalParser.TimeString(body) ?? throw PortalException.BadResponse();
    }

    /// <summary>Checks whether a persisted session is still active on the portal.</summary>
    public async Task<SessionValidation> ValidateSessionAsync(PortalSession session)
    {
        try
        {
            string time = await RemainingTimeAsync(session).ConfigureAwait(false);
            return SessionValidation.Active(time);
        }
        catch (PortalException ex) when (ex.Kind == PortalErrorKind.BadResponse)
        {
            // The portal answered, but without a time: the session is gone.
            return SessionValidation.Expired;
        }
        catch (Exception)
        {
            return SessionValidation.Unreachable;
        }
    }

    // HTTP plumbing. Any transport failure (no route, DNS, TLS, timeout) means "not reachable".

    private async Task<string> GetAsync(Uri url)
    {
        try
        {
            byte[] data = await _transport.SendAsync("GET", url, null, RequestTimeout).ConfigureAwait(false);
            return Encoding.UTF8.GetString(data);
        }
        catch (Exception ex) when (ex is not PortalException)
        {
            throw PortalException.PortalUnreachable(ex);
        }
    }

    private async Task<string> PostAsync(Uri url, List<KeyValuePair<string, string>> form)
    {
        try
        {
            byte[] body = Encoding.UTF8.GetBytes(EncodeForm(form));
            byte[] data = await _transport.SendAsync("POST", url, body, RequestTimeout).ConfigureAwait(false);
            return Encoding.UTF8.GetString(data);
        }
        catch (Exception ex) when (ex is not PortalException)
        {
            throw PortalException.PortalUnreachable(ex);
        }
    }

    /// <summary>application/x-www-form-urlencoded encoding ('+', '@', '&amp;', '=' must be escaped).</summary>
    internal static string EncodeForm(IEnumerable<KeyValuePair<string, string>> form) =>
        string.Join("&", form.Select(pair => PercentEncode(pair.Key) + "=" + PercentEncode(pair.Value)));

    private static string PercentEncode(string value)
    {
        var encoded = new StringBuilder();
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            char c = (char)b;
            bool unreserved = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                || c == '-' || c == '.' || c == '_' || c == '*';
            if (unreserved)
            {
                encoded.Append(c);
            }
            else
            {
                encoded.Append('%').Append(b.ToString("X2"));
            }
        }
        return encoded.ToString();
    }
}
