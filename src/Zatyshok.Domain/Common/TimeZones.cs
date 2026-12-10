namespace Zatyshok.Domain.Common;

/// <summary>
/// Time zones of the hotels by their IANA ids, e.g. "Europe/Kyiv" (12.1.2). Shared by Rooms (the current date
/// and the cancellation deadline of a hotel) and Notifications (times in a letter are hotel-local).
/// </summary>
public static class TimeZones
{
    /// <summary>The zone of <paramref name="timeZoneId"/>; throws <see cref="TimeZoneNotFoundException"/> for an unknown id.</summary>
    public static TimeZoneInfo Find(string timeZoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException) when (timeZoneId == "Europe/Kyiv")
        {
            // Windows builds with an older ICU know Kyiv only by its former IANA id.
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Kiev");
        }
    }

    /// <summary>The hotel-local time of a moment in UTC.</summary>
    public static DateTime ToLocal(DateTime utc, string timeZoneId)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Find(timeZoneId));
}
