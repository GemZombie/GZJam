using System.Globalization;

namespace GZJam.UI;

/// <summary>Times as the song lists say them, in GZJam and GZCrate alike.</summary>
public static class When
{
    /// <summary>
    /// When a file arrived (#383), as a file manager says it, in the computer's own format:
    /// "Today 8:42 PM", "Yesterday 6:10 PM", then "11/3/2026 8:42 PM"; "" for none.
    /// </summary>
    public static string Added(DateTime? utc, DateTime? nowUtc = null)
    {
        if (utc is not { } then)
            return "";
        DateTime now = (nowUtc ?? DateTime.UtcNow).ToLocalTime();
        DateTime local = then.ToLocalTime();
        string time = local.ToString("t", CultureInfo.CurrentCulture);
        return (now.Date - local.Date).Days switch
        {
            0 => "Today " + time,
            1 => "Yesterday " + time,
            _ => local.ToString("d", CultureInfo.CurrentCulture) + " " + time,
        };
    }

    /// <summary>How long ago, briefly: "Today", "3 days", "2 wk", "5 mo", "2 yr"; "" for never.</summary>
    public static string Ago(DateTime? utc, DateTime? nowUtc = null)
    {
        if (utc is not { } then)
            return "";
        DateTime now = (nowUtc ?? DateTime.UtcNow).ToLocalTime();
        DateTime local = then.ToLocalTime();
        int days = (now.Date - local.Date).Days;
        return days switch
        {
            <= 0 => "Today",
            1 => "1 day",
            < 14 => $"{days} days",
            < 60 => $"{days / 7} wk",
            < 730 => $"{days / 30} mo",
            _ => $"{days / 365} yr",
        };
    }
}
