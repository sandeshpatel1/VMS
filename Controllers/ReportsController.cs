using System.Globalization;
using System.Text;
using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

/// <summary>Everything the report screen can filter by. Binds straight from the query string.</summary>
public class ReportFilter
{
    public string? Preset { get; set; }          // today | 7d | 30d | 90d | month | lastmonth | custom
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Purpose { get; set; }
    public int? Status { get; set; }
    public string? Flat { get; set; }            // flat label such as A-501
    public long? LoggedBy { get; set; }
    public string? Q { get; set; }
    public bool Compare { get; set; } = true;
}

[Authorize(Roles = Roles.Admin)]
public class ReportsController : AppController
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string Iso = "yyyy-MM-ddTHH:mm:ss";

    public ReportsController(AppDbContext db) : base(db) { }

    /// <summary>One visit, with every time already converted to the society's local time.</summary>
    private sealed record Visit(long Id, string Code, string Name, string Mobile, string Purpose, string Flat, string Resident,
        int Status, DateTime Created, DateTime? In, DateTime? Out, string LoggedBy, bool Pre,
        string? DecidedBy, string? Decision, DateTime? DecidedAt, string? Remarks, string Source);

    // ---------------------------------------------------------------- page shell
    public async Task<IActionResult> Index()
    {
        var sid = SocietyId;
        var used = await Db.VisitorRequests.Where(v => v.SocietyId == sid).Select(v => v.Purpose).Distinct().ToListAsync();
        ViewBag.Purposes = Lists.Purposes.Concat(Lists.PreCategories)
            .Concat(used.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray();
        ViewBag.Statuses = VisitStatus.All;
        var flats = await Db.Flats.Include(f => f.Wing).Where(f => f.SocietyId == sid).ToListAsync();
        ViewBag.Flats = flats.Select(f => f.Label).Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        ViewBag.Staff = (await Db.Users
            .Where(u => u.SocietyId == sid && (u.Role.RoleCode == "ADMIN" || u.Role.RoleCode == "WATCHMAN"))
            .OrderBy(u => u.FullName).ToListAsync())
            .Select(u => new SelectListItem(u.FullName, u.UserId.ToString())).ToList();
        ViewBag.SocietyName = User.SocietyName();
        return View();
    }

    // ---------------------------------------------------------------- JSON for the dashboard
    [HttpGet]
    public async Task<IActionResult> Data(ReportFilter f)
    {
        var sid = SocietyId;
        var (start, last) = Range(f);                    // local dates
        var end = last.AddDays(1);
        var span = (int)(last - start).TotalDays + 1;
        var prevStart = start.AddDays(-span);

        var flatIds = await FlatIdsAsync(f.Flat);
        var rows = await LoadAsync(f, start, end, flatIds);
        var prev = f.Compare ? await LoadAsync(f, prevStart, start, flatIds) : new List<Visit>();
        var hasPrev = f.Compare && prev.Count > 0;

        // ---- time series (hourly for one day, daily up to ~3 months, then weekly)
        var gran = span == 1 ? "hour" : span <= 92 ? "day" : "week";
        var n = gran == "hour" ? 24 : gran == "day" ? span : (int)Math.Ceiling(span / 7.0);
        int Idx(DateTime d, DateTime s) => gran == "hour" ? d.Hour
            : gran == "day" ? (int)(d.Date - s.Date).TotalDays
            : (int)(d.Date - s.Date).TotalDays / 7;
        var cur = new int[n]; var prv = new int[n];
        foreach (var v in rows) { var i = Idx(v.Created, start); if (i >= 0 && i < n) cur[i]++; }
        foreach (var v in prev) { var i = Idx(v.Created, prevStart); if (i >= 0 && i < n) prv[i]++; }
        var series = Enumerable.Range(0, n).Select(i => new
        {
            label = gran == "hour" ? DateTime.Today.AddHours(i).ToString("h tt", Inv)
                  : start.AddDays(gran == "day" ? i : i * 7).ToString("dd MMM", Inv),
            key = gran == "hour" ? i.ToString() : start.AddDays(gran == "day" ? i : i * 7).ToString("yyyy-MM-dd"),
            count = cur[i],
            prev = prv[i]
        }).ToList();

        // ---- headline numbers
        var c = Summarise(rows);
        var p = Summarise(prev);
        var inside = await Db.VisitorRequests.CountAsync(v => v.SocietyId == sid && v.StatusId == VisitStatus.Entered);
        double? P(double x) => hasPrev ? x : null;
        var kpis = new[]
        {
            Kpi("total", "Visitors", c.Total, P(p.Total), "n", "registered at the gate"),
            Kpi("entered", "Entered", c.Entered, P(p.Entered), "n", "checked in"),
            Kpi("unique", "Unique visitors", c.Unique, P(p.Unique), "n", "different mobile numbers"),
            Kpi("repeat", "Repeat visitors", c.Repeat, P(p.Repeat), "n", "came more than once"),
            Kpi("rej", "Rejection rate", c.Total == 0 ? 0 : 100.0 * c.Rejected / c.Total, P(p.Total == 0 ? 0 : 100.0 * p.Rejected / p.Total), "pct", $"{c.Rejected} rejected"),
            Kpi("stay", "Average stay", c.AvgStay, P(p.AvgStay), "min", "from check-in to check-out"),
            Kpi("pre", "Pre-approved share", c.PreShare, P(p.PreShare), "pct", "pre-approved by a resident"),
            Kpi("inside", "Inside right now", inside, null, "n", "all flats, live")
        };

        // ---- when do people arrive
        var heat = Enumerable.Range(0, 7).Select(_ => new int[24]).ToArray();
        var byHour = new int[24]; var byDow = new int[7];
        foreach (var v in rows)
        {
            var d = ((int)v.Created.DayOfWeek + 6) % 7;
            heat[d][v.Created.Hour]++; byHour[v.Created.Hour]++; byDow[d]++;
        }
        var peakHour = rows.Count == 0 ? -1 : Array.IndexOf(byHour, byHour.Max());
        var peakDay = rows.Count == 0 ? -1 : Array.IndexOf(byDow, byDow.Max());

        // ---- breakdowns
        var purposes = rows.GroupBy(v => v.Purpose)
            .Select(g => new { name = g.Key, count = g.Count(), prev = prev.Count(x => x.Purpose == g.Key) })
            .OrderByDescending(x => x.count).ToList();
        var statuses = rows.GroupBy(v => v.Status)
            .Select(g => new { name = Ui.StatusLabel(g.Key), count = g.Count() }).OrderByDescending(x => x.count).ToList();
        var approved = rows.Count(v => v.Status is VisitStatus.Accepted or VisitStatus.Preapproved or VisitStatus.Entered or VisitStatus.Exited);
        var funnel = new[]
        {
            new { label = "Registered", count = rows.Count },
            new { label = "Approved", count = approved },
            new { label = "Entered", count = c.Entered },
            new { label = "Checked out", count = rows.Count(v => v.Out.HasValue) }
        };
        var flats = rows.GroupBy(v => v.Flat)
            .Select(g => new { name = g.Key, count = g.Count() }).OrderByDescending(x => x.count).Take(10).ToList();
        var stayByPurpose = rows.Where(v => v.In.HasValue && v.Out.HasValue)
            .GroupBy(v => v.Purpose)
            .Select(g => new { name = g.Key, count = Math.Round(g.Average(v => (v.Out!.Value - v.In!.Value).TotalMinutes)) })
            .OrderByDescending(x => x.count).ToList();
        var repeat = rows.GroupBy(v => v.Mobile).Where(g => g.Count() > 1)
            .Select(g => new
            {
                name = g.OrderByDescending(v => v.Created).First().Name,
                mobile = g.Key,
                count = g.Count(),
                last = g.Max(v => v.Created).ToString("dd MMM", Inv)
            }).OrderByDescending(x => x.count).Take(8).ToList();
        var staff = rows.GroupBy(v => v.LoggedBy)
            .Select(g => new { name = g.Key, count = g.Count() }).OrderByDescending(x => x.count).ToList();

        // ---- deliveries and alerts in the same window
        var sUtc = Tz.ToUtc(start); var eUtc = Tz.ToUtc(end);
        var dq = Db.DeliveryEntries.AsNoTracking().Where(d => d.SocietyId == sid && d.EntryAtUtc >= sUtc && d.EntryAtUtc < eUtc);
        if (flatIds != null) dq = dq.Where(d => flatIds.Contains(d.FlatId));
        var dl = await dq.ToListAsync();
        var picked = dl.Where(d => d.ExitAtUtc.HasValue).Select(d => (d.ExitAtUtc!.Value - d.EntryAtUtc).TotalMinutes).ToList();
        var other = new
        {
            deliveries = dl.Count,
            waiting = dl.Count(d => d.ExitAtUtc == null),
            avgPickup = picked.Count == 0 ? 0 : Math.Round(picked.Average()),
            emergencies = await Db.EmergencyAlerts.CountAsync(e => e.SocietyId == sid && e.RaisedAtUtc >= sUtc && e.RaisedAtUtc < eUtc),
            byCompany = dl.GroupBy(d => d.CompanyService).Select(g => new { name = g.Key, count = g.Count() }).OrderByDescending(x => x.count).ToList()
        };

        var table = rows.Take(1000).Select(v => new
        {
            id = v.Id,
            code = v.Code,
            name = v.Name,
            mobile = v.Mobile,
            purpose = v.Purpose,
            flat = v.Flat,
            resident = v.Resident,
            status = v.Status,
            statusText = Ui.StatusText(v.Status),
            statusClass = Ui.StatusClass(v.Status),
            created = v.Created.ToString(Iso, Inv),
            inTime = v.In?.ToString(Iso, Inv),
            outTime = v.Out?.ToString(Iso, Inv),
            stay = v.In.HasValue && v.Out.HasValue ? Math.Round((v.Out.Value - v.In.Value).TotalMinutes) : (double?)null,
            loggedBy = v.LoggedBy,
            source = v.Source,
            decidedBy = v.DecidedBy,
            decision = v.Decision,
            decidedAt = v.DecidedAt?.ToString(Iso, Inv),
            pre = v.Pre
        }).ToList();

        return Json(new
        {
            society = User.SocietyName(),
            range = new
            {
                from = start.ToString("yyyy-MM-dd"),
                to = last.ToString("yyyy-MM-dd"),
                span,
                gran,
                label = span == 1 ? start.ToString("dd MMM yyyy", Inv) : $"{start.ToString("dd MMM yyyy", Inv)} to {last.ToString("dd MMM yyyy", Inv)}",
                prevLabel = hasPrev ? (span == 1 ? prevStart.ToString("dd MMM yyyy", Inv) : $"{prevStart.ToString("dd MMM", Inv)} to {start.AddDays(-1).ToString("dd MMM yyyy", Inv)}") : null
            },
            kpis, series, heat, peakHour, peakDay, purposes, statuses, funnel, flats, stayByPurpose, repeat, staff, other,
            rows = table,
            total = rows.Count
        });
    }

    // ---------------------------------------------------------------- CSV of exactly what is on screen
    public async Task<IActionResult> Export(ReportFilter f)
    {
        var (start, last) = Range(f);
        var rows = await LoadAsync(f, start, last.AddDays(1), await FlatIdsAsync(f.Flat));
        var society = User.SocietyName();
        var sb = new StringBuilder();
        sb.AppendLine("Society,Visitor ID,Name,Mobile,Purpose,Flat,Resident,Status,Registered,In time,Out time,Stay (min),Pre-approved,Decision,Decision by,Decision at,Logged by,Source,Remarks");
        foreach (var v in rows)
        {
            var stay = v.In.HasValue && v.Out.HasValue ? Math.Round((v.Out.Value - v.In.Value).TotalMinutes).ToString(Inv) : "";
            sb.AppendLine(string.Join(",", new[]
            {
                Ui.CsvCell(society), Ui.CsvCell(v.Code), Ui.CsvCell(v.Name), Ui.CsvCell(v.Mobile), Ui.CsvCell(v.Purpose),
                Ui.CsvCell(v.Flat), Ui.CsvCell(v.Resident), Ui.CsvCell(Ui.StatusLabel(v.Status)),
                Ui.CsvCell(v.Created.ToString("yyyy-MM-dd HH:mm", Inv)),
                Ui.CsvCell(v.In?.ToString("yyyy-MM-dd HH:mm", Inv)), Ui.CsvCell(v.Out?.ToString("yyyy-MM-dd HH:mm", Inv)),
                Ui.CsvCell(stay), Ui.CsvCell(v.Pre ? "Yes" : "No"),
                Ui.CsvCell(v.Decision), Ui.CsvCell(v.DecidedBy), Ui.CsvCell(v.DecidedAt?.ToString("yyyy-MM-dd HH:mm", Inv)),
                Ui.CsvCell(v.LoggedBy), Ui.CsvCell(v.Source), Ui.CsvCell(v.Remarks)
            }));
        }
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"visitors_{start:yyyyMMdd}_{last:yyyyMMdd}.csv");
    }

    // ---------------------------------------------------------------- helpers
    private static (DateTime start, DateTime last) Range(ReportFilter f)
    {
        var today = Tz.Today;
        switch ((f.Preset ?? "7d").ToLowerInvariant())
        {
            case "today": return (today, today);
            case "30d": return (today.AddDays(-29), today);
            case "90d": return (today.AddDays(-89), today);
            case "month": return (new DateTime(today.Year, today.Month, 1), today);
            case "lastmonth":
                {
                    var first = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
                    return (first, first.AddMonths(1).AddDays(-1));
                }
            case "custom":
                {
                    var a = (f.From ?? today.AddDays(-6)).Date;
                    var b = (f.To ?? today).Date;
                    if (b < a) (a, b) = (b, a);
                    if ((b - a).TotalDays > 366) a = b.AddDays(-366);
                    return (a, b);
                }
            default: return (today.AddDays(-6), today);
        }
    }

    /// <summary>Flat ids behind a flat label such as A-501. Null means no flat filter.</summary>
    private async Task<List<long>?> FlatIdsAsync(string? label)
    {
        if (string.IsNullOrEmpty(label)) return null;
        var sid = SocietyId;
        var flats = await Db.Flats.Include(x => x.Wing).Where(x => x.SocietyId == sid).ToListAsync();
        return flats.Where(x => string.Equals(x.Label, label, StringComparison.OrdinalIgnoreCase)).Select(x => x.FlatId).ToList();
    }

    private async Task<List<Visit>> LoadAsync(ReportFilter f, DateTime startLocal, DateTime endLocal, List<long>? flatIds)
    {
        var sid = SocietyId;
        var s = Tz.ToUtc(startLocal); var e = Tz.ToUtc(endLocal);
        IQueryable<VisitorRequest> q = Db.VisitorRequests.AsNoTracking()
            .Where(v => v.SocietyId == sid && v.SubmittedAtUtc >= s && v.SubmittedAtUtc < e)
            .Include(v => v.Flat).ThenInclude(x => x.Wing)
            .Include(v => v.CreatedBy).Include(v => v.Preapprover).Include(v => v.GateEntries)
            .Include(v => v.Decisions).ThenInclude(d => d.DecisionBy)
            .AsSplitQuery();

        var purpose = f.Purpose; var status = f.Status; var by = f.LoggedBy; var text = f.Q?.Trim();
        if (!string.IsNullOrEmpty(purpose)) q = q.Where(v => v.Purpose == purpose);
        if (status.HasValue) q = q.Where(v => v.StatusId == status.Value);
        if (flatIds != null) q = q.Where(v => flatIds.Contains(v.FlatId));
        if (by.HasValue) q = q.Where(v => v.CreatedByUserId == by.Value);
        if (!string.IsNullOrEmpty(text))
        {
            long.TryParse(new string(text.Where(char.IsDigit).ToArray()), out var num);
            q = q.Where(v => v.VisitorName.Contains(text) || v.VisitorMobile.Contains(text) || (num > 0 && v.VisitorRequestId == num));
        }

        var list = await q.OrderByDescending(v => v.SubmittedAtUtc).Take(20000).ToListAsync();

        var owners = await Db.FlatResidents.Where(r => r.Flat.SocietyId == sid && r.IsActive)
            .OrderByDescending(r => r.IsPrimaryOwner).Select(r => new { r.FlatId, r.User.FullName }).ToListAsync();
        var ownerByFlat = owners.GroupBy(o => o.FlatId).ToDictionary(g => g.Key, g => g.First().FullName);

        return list.Select(v =>
        {
            var d = v.GetDecision();
            var inT = v.InTimeUtc; var outT = v.OutTimeUtc;
            return new Visit(v.VisitorRequestId, v.Code, v.VisitorName, v.VisitorMobile, v.Purpose ?? "Other", v.Flat.Label,
                ownerByFlat.TryGetValue(v.FlatId, out var o) ? o : "", v.StatusId, Tz.ToLocal(v.SubmittedAtUtc),
                inT.HasValue ? Tz.ToLocal(inT.Value) : null, outT.HasValue ? Tz.ToLocal(outT.Value) : null,
                v.CreatedBy?.FullName ?? "-", v.PreapprovedByUserId.HasValue,
                d?.Name, d?.Verb, d?.AtUtc.HasValue == true ? Tz.ToLocal(d.AtUtc!.Value) : null, v.Remarks, Ui.SourceLabel(v.RequestSource));
        }).ToList();
    }

    private sealed record Calc(int Total, int Entered, int Rejected, int Cancelled, int Pending,
                               double AvgStay, int Unique, int Repeat, double PreShare);

    private static Calc Summarise(List<Visit> l)
    {
        var stays = l.Where(v => v.In.HasValue && v.Out.HasValue).Select(v => (v.Out!.Value - v.In!.Value).TotalMinutes).ToList();
        return new Calc(
            l.Count,
            l.Count(v => v.In.HasValue),
            l.Count(v => v.Status == VisitStatus.Rejected),
            l.Count(v => v.Status == VisitStatus.Cancelled),
            l.Count(v => v.Status == VisitStatus.Pending),
            stays.Count == 0 ? 0 : stays.Average(),
            l.Select(v => v.Mobile).Distinct().Count(),
            l.GroupBy(v => v.Mobile).Count(g => g.Count() > 1),
            l.Count == 0 ? 0 : 100.0 * l.Count(v => v.Pre) / l.Count);
    }

    /// <summary>Change against the previous period: percent for counts, percentage points for rates.</summary>
    private static object Kpi(string id, string label, double value, double? prev, string fmt, string hint)
    {
        double? delta = null;
        if (prev.HasValue)
        {
            if (fmt == "pct") delta = Math.Round(value - prev.Value, 1);
            else if (prev.Value > 0) delta = Math.Round((value - prev.Value) / prev.Value * 100, 1);
        }
        return new { id, label, value = Math.Round(value, 1), prev, delta, unit = fmt == "pct" ? "pts" : "%", fmt, hint };
    }
}
