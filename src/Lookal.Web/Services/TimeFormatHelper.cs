namespace Lookal.Web.Services;

// srp - utc to philippine time (asia/manila) conversion lng ung trabaho pra di paulit-ulit sa views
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
