using System.Text.RegularExpressions;

namespace NautaConnect.Core;

/// <summary>
/// Pure parsing helpers for ETECSA captive portal HTML responses.
/// Kept free of networking so they can be unit-tested against fixtures.
/// </summary>
public static class PortalParser
{
    /// <summary>Value of a hidden form input, matched by its <c>name</c> attribute.</summary>
    public static string? HiddenInputValue(string name, string html) =>
        FirstMatch("name=[\"']" + Regex.Escape(name) + "[\"'][^>]*?value=[\"']([^\"']*)[\"']", html);

    /// <summary>Session handle required by LogoutServlet, present after a successful login.</summary>
    public static string? AttributeUuid(string html) =>
        FirstMatch("ATTRIBUTE_UUID=([A-Fa-f0-9]+)", html);

    /// <summary>Error message the portal reports through a JavaScript alert().</summary>
    public static string? AlertMessage(string html) =>
        FirstMatch("alert\\s*\\(\\s*[\"']([^\"']+)[\"']", html);

    /// <summary>Remaining time (HH:MM:SS, hours may exceed two digits) from EtecsaQueryServlet.</summary>
    public static string? TimeString(string body) =>
        FirstMatch("([0-9]{1,3}:[0-9]{2}:[0-9]{2})", body);

    private static string? FirstMatch(string pattern, string text)
    {
        Match match = Regex.Match(text, pattern, RegexOptions.Singleline);
        return match.Success ? match.Groups[1].Value : null;
    }
}
