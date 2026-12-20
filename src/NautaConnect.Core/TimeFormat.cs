using System;
using System.Globalization;

namespace NautaConnect.Core;

public static class TimeFormat
{
    /// <summary>Elapsed session time as H:MM:SS.</summary>
    public static string Elapsed(TimeSpan elapsed)
    {
        long total = Math.Max(0, (long)elapsed.TotalSeconds);
        return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", total / 3600, total % 3600 / 60, total % 60);
    }

    /// <summary>Remaining time as M:SS, or H:MM:SS from one hour up.</summary>
    public static string Countdown(TimeSpan remaining)
    {
        long total = Math.Max(0, (long)Math.Ceiling(remaining.TotalSeconds));
        if (total >= 3600)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", total / 3600, total % 3600 / 60, total % 60);
        }
        return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", total / 60, total % 60);
    }

    /// <summary>
    /// Total minutes for the custom disconnect timer. Empty fields count as 0;
    /// returns null for negative, non-numeric, overflowing or zero-length durations.
    /// </summary>
    public static int? ParseCustomDurationMinutes(string hoursText, string minutesText)
    {
        int? hours = ParseNonNegativeInt(hoursText);
        int? minutes = ParseNonNegativeInt(minutesText);
        if (hours is null || minutes is null)
        {
            return null;
        }

        long total = (long)hours.Value * 60 + minutes.Value;
        // The deadline is computed in seconds, so keep total * 60 inside int range.
        if (total <= 0 || total > int.MaxValue / 60)
        {
            return null;
        }
        return (int)total;
    }

    private static int? ParseNonNegativeInt(string raw)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return 0;
        }
        return int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : null;
    }
}
