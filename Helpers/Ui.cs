using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using DwaarixVMS.Models;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace DwaarixVMS.Helpers;

public static class ClaimsExtensions
{
    public static long UserId(this ClaimsPrincipal user) =>
        long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    public static int SocietyId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue("SocietyId"), out var id) ? id : 0;

    public static string SocietyName(this ClaimsPrincipal user) => user.FindFirstValue("SocietyName") ?? "";
}

/// <summary>The database stores UTC. Everything shown or typed is in the signed-in society's time zone (claim TimeZoneId, default India).</summary>
public static class Tz
{
    public static IHttpContextAccessor? Accessor;
    private static readonly ConcurrentDictionary<string, TimeZoneInfo> Cache = new();

    public static TimeZoneInfo Zone()
    {
        var id = Accessor?.HttpContext?.User.FindFirstValue("TimeZoneId");
        if (string.IsNullOrWhiteSpace(id)) id = "Asia/Kolkata";
        return Cache.GetOrAdd(id, Resolve);
    }

    private static TimeZoneInfo Resolve(string id)
    {
        foreach (var candidate in new[] { id, "Asia/Kolkata", "India Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(candidate); } catch { /* try the next name */ }
        }
        return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
    }

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone());

    public static DateTime ToUtc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone());

    public static DateTime Now => ToLocal(DateTime.UtcNow);
    public static DateTime Today => Now.Date;
}

public static class Ui
{
    public static string StatusClass(int status) => status switch
    {
        VisitStatus.Entered => "in",
        VisitStatus.Exited => "out",
        VisitStatus.Pending => "pending",
        VisitStatus.Accepted or VisitStatus.Preapproved => "ok",
        VisitStatus.Rejected => "bad",
        _ => "muted"
    };

    public static string StatusText(int status) => status switch
    {
        VisitStatus.Entered => "IN",
        VisitStatus.Exited => "OUT",
        VisitStatus.Pending => "Pending",
        VisitStatus.Accepted => "Approved",
        VisitStatus.Preapproved => "Pre-approved",
        VisitStatus.Rejected => "Rejected",
        VisitStatus.Cancelled => "Cancelled",
        VisitStatus.Expired => "Expired",
        _ => "Unknown"
    };

    public static string StatusLabel(int status) => status switch
    {
        VisitStatus.Entered => "Inside",
        VisitStatus.Exited => "Checked out",
        _ => StatusText(status)
    };

    public static string SourceLabel(string? s) => s switch
    {
        "WEB_ADMIN" => "Web (Admin)",
        "WEB_WATCHMAN" => "Web (Watchman)",
        "WEB_OWNER" => "Web (Owner)",
        "WATCHMAN_APP" => "Watchman app",
        "OWNER_APP" => "Owner app",
        "QR_FORM" => "QR form",
        null or "" => "-",
        _ => s
    };

    public static string PassCode(string? token) => token is { Length: >= 8 } ? token[..8].ToUpperInvariant() : "-";

    public static string NoteTone(string? code) => code switch
    {
        "VISITOR_ENTERED" or "VISITOR_ACCEPTED" or "PREAPPROVAL" => "ok",
        "VISITOR_EXITED" or "VISITOR_REJECTED" or "VISITOR_CANCELLED" or "EMERGENCY" => "bad",
        "VISITOR_REQUEST" => "warn",
        _ => "info"
    };

    public static string NoteGlyph(string? code) => code switch
    {
        "DELIVERY" => "truck",
        "EMERGENCY" => "alert",
        "PREAPPROVAL" => "check-square",
        "VISITOR_EXITED" or "VISITOR_REJECTED" or "VISITOR_CANCELLED" => "x",
        "VISITOR_REQUEST" => "clock",
        _ => "check"
    };

    public static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        return parts.Length == 1 ? parts[0][..1].ToUpper() : (parts[0][..1] + parts[^1][..1]).ToUpper();
    }

    /// <summary>Takes a UTC value, shows it in the society's local time.</summary>
    public static string Dt(DateTime? utc) =>
        utc.HasValue ? Tz.ToLocal(utc.Value).ToString("dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture) : "-";

    public static string Tm(DateTime? utc) =>
        utc.HasValue ? Tz.ToLocal(utc.Value).ToString("hh:mm tt", CultureInfo.InvariantCulture) : "-";

    public static IHtmlContent Icon(this IHtmlHelper html, string name) =>
        new HtmlString($"<svg class=\"ic\" aria-hidden=\"true\"><use href=\"#i-{name}\"/></svg>");

    public static string CsvCell(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
}
