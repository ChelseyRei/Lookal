namespace Lookal.Web.Services;

// shared helper pra i-convert ung utc timestamps sa philippine time (asia/manila) sa mga views
public static class TimeFormatHelper
{
    private static readonly TimeZoneInfo ManilaZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    public static DateTime ToManilaTime(DateTime utc)
    {
        var normalized = utc.Kind switch
        {
            DateTimeKind.Utc => utc,
            DateTimeKind.Local => utc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(utc, DateTimeKind.Utc)
        };

        return TimeZoneInfo.ConvertTimeFromUtc(normalized, ManilaZone);
    }

    public static string FormatManilaDateTime(DateTime utc) =>
        $"{ToManilaTime(utc):MMM d, yyyy · h:mm tt} PHT";

    public static string FormatManilaDate(DateTime utc) =>
        ToManilaTime(utc).ToString("MMM d, yyyy");
}
