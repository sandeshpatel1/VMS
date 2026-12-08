using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using DwaarixVMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace DwaarixVMS.Controllers;

public class VisitorsController : AppController
{
    private readonly NotificationService _notify;
    private readonly AuditService _audit;
    public VisitorsController(AppDbContext db, NotificationService notify, AuditService audit) : base(db) { _notify = notify; _audit = audit; }

    public async Task<IActionResult> Index(string? q, int? status, DateTime? date)
    {
        var query = await VisitsAsync();
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            long.TryParse(new string(q.Where(char.IsDigit).ToArray()), out var num);
            query = query.Where(v => v.VisitorName.Contains(q) || v.VisitorMobile.Contains(q) ||
                                     v.Flat.FlatNumber.Contains(q) || (num > 0 && v.VisitorRequestId == num));
        }
        if (status.HasValue) query = query.Where(v => v.StatusId == status.Value);
        if (date.HasValue)
        {
            var from = Tz.ToUtc(date.Value.Date);
            var to = from.AddDays(1);
            query = query.Where(v => v.SubmittedAtUtc >= from && v.SubmittedAtUtc < to);
        }
        var items = await query.OrderByDescending(v => v.SubmittedAtUtc).Take(200).ToListAsync();
        await MarkPhotosAsync(items);
        return View(new VisitorListVM { Items = items, Q = q, Status = status, Date = date });
    }

    /// <summary>Gate lookup: pass code (first 8 characters of the token), full QR text, or visitor id such as V000123.</summary>
    [Authorize(Roles = Roles.Staff), HttpGet]
    public async Task<IActionResult> Find(string? code)
    {
        code = (code ?? "").Trim();
        if (code.Length == 0) return RedirectToAction("Index", "Home");

        var query = await VisitsAsync();
        var token = code.ToLowerInvariant();
        if (token.Length >= 6)
        {
            var hits = await query.Where(x => x.PassQrToken != null && x.PassQrToken.StartsWith(token))
                .OrderByDescending(x => x.SubmittedAtUtc).Select(x => x.VisitorRequestId).Take(2).ToListAsync();
            if (hits.Count == 1) return RedirectToAction(nameof(Details), new { id = hits[0] });
            if (hits.Count > 1)
            {
                FlashErr("More than one visit matches this code. Enter the full code or the visitor ID.");
                return RedirectToAction("Index", "Home");
            }
        }

        var digits = code.StartsWith("V", StringComparison.OrdinalIgnoreCase) ? code[1..] : code;
        if (long.TryParse(digits, out var id) && await query.AnyAsync(x => x.VisitorRequestId == id))
            return RedirectToAction(nameof(Details), new { id });

        FlashErr("No visit found for \"" + code + "\" in this society.");
        return RedirectToAction("Index", "Home");
    }

    [Authorize(Roles = Roles.Staff), HttpGet]
    public async Task<IActionResult> Create()
    {
        await LoadFlatsAsync();
        return View(new VisitorCreateVM());
    }

    [Authorize(Roles = Roles.Staff), HttpPost]
    public async Task<IActionResult> Create(VisitorCreateVM vm)
    {
        var sid = SocietyId;
        Flat? flat = null;
        if (vm.FlatId.HasValue)
        {
            flat = await Db.Flats.Include(f => f.Wing)
                .FirstOrDefaultAsync(f => f.FlatId == vm.FlatId.Value && f.SocietyId == sid && f.IsActive && !f.IsSuspended);
            if (flat == null) ModelState.AddModelError(nameof(vm.FlatId), "This flat is not available");
        }

        byte[]? photo = null;
        if (!string.IsNullOrWhiteSpace(vm.PhotoData))
        {
            photo = ParsePhoto(vm.PhotoData);
            if (photo == null) ModelState.AddModelError(nameof(vm.PhotoData), "The photo could not be read. Capture it again or skip it.");
        }

        if (!ModelState.IsValid)
        {
            await LoadFlatsAsync();
            return View(vm);
        }

        var now = DateTime.UtcNow;
        var v = new VisitorRequest
        {
            SocietyId = sid,
            FlatId = flat!.FlatId,
            VisitorName = vm.VisitorName.Trim(),
            VisitorMobile = vm.Mobile,
            Purpose = vm.Purpose,
            Remarks = string.IsNullOrWhiteSpace(vm.Remarks) ? null : vm.Remarks.Trim(),
            StatusId = VisitStatus.Pending,
            RequestSource = Source,
            SubmittedAtUtc = now,
            CreatedByUserId = UserId,
            ValidUntilUtc = now.AddHours(8),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        Db.VisitorRequests.Add(v);
        await Db.SaveChangesAsync();

        if (photo != null)
            await Db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.dwaarix_VisitorRequests SET VisitorPhoto = {photo} WHERE VisitorRequestId = {v.VisitorRequestId}");

        await _notify.ToFlatAsync(v.FlatId, "Visitor at the gate",
            $"{v.VisitorName} ({v.Purpose}) is waiting. Approve or reject the entry.", "VISITOR_REQUEST",
            visitorId: v.VisitorRequestId, approversOnly: true);

        await _audit.LogAsync("VISITOR_REGISTERED", "VisitorRequest", v.VisitorRequestId, $"{v.VisitorName} registered for flat {flat.Label} via {Source}.");
        FlashOk("Visitor registered. Waiting for the resident to approve.");
        return RedirectToAction(nameof(Details), new { id = v.VisitorRequestId });
    }

    public async Task<IActionResult> Details(long id)
    {
        var v = await (await VisitsAsync())
            .Include(x => x.CreatedBy).Include(x => x.Preapprover).Include(x => x.GateEntries)
            .Include(x => x.Decisions).ThenInclude(d => d.DecisionBy)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.VisitorRequestId == id);
        if (v == null) return NotFound();
        await MarkPhotosAsync(new[] { v });
        return View(v);
    }

    public async Task<IActionResult> Pass(long id)
    {
        var v = await (await VisitsAsync()).FirstOrDefaultAsync(x => x.VisitorRequestId == id);
        if (v == null) return NotFound();
        if (!VisitStatus.HasPass(v.StatusId))
        {
            FlashErr("A pass is available once the visit is approved.");
            return RedirectToAction(nameof(Details), new { id });
        }
        await MarkPhotosAsync(new[] { v });
        return View(v);
    }

    public async Task<IActionResult> Qr(long id)
    {
        var v = await (await VisitsAsync()).FirstOrDefaultAsync(x => x.VisitorRequestId == id);
        if (v == null) return NotFound();
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(v.PassQrToken ?? v.Code, QRCodeGenerator.ECCLevel.Q);
        var png = new PngByteQRCode(data).GetGraphic(8);
        return File(png, "image/png");
    }

    /// <summary>Serves the stored photo. Residents can only open photos of visits to their own flats.</summary>
    public async Task<IActionResult> Photo(long id)
    {
        if (!await (await VisitsAsync()).AnyAsync(v => v.VisitorRequestId == id)) return NotFound();
        var bytes = await Db.Database
            .SqlQuery<byte[]>($"SELECT VisitorPhoto AS [Value] FROM dbo.dwaarix_VisitorRequests WHERE VisitorRequestId = {id}")
            .FirstOrDefaultAsync();
        if (bytes == null || bytes.Length < 4) return NotFound();
        Response.Headers.CacheControl = "private, max-age=3600";
        var type = bytes[0] == 0x89 ? "image/png" : bytes[0] == 0x52 ? "image/webp" : "image/jpeg";
        return File(bytes, type);
    }

    [HttpPost]
    public async Task<IActionResult> Decide(long id, bool approve, string? returnUrl)
    {
        var v = await (await VisitsAsync()).FirstOrDefaultAsync(x => x.VisitorRequestId == id);
        if (v == null) return NotFound();
        if (v.StatusId != VisitStatus.Pending)
        {
            FlashErr("This visit was already handled.");
            return BackTo(returnUrl, nameof(Details), new { id });
        }

        var uid = UserId;
        if (IsResident && !await Db.FlatResidents.AnyAsync(r => r.UserId == uid && r.FlatId == v.FlatId && r.IsActive && r.CanApproveVisitors))
        {
            FlashErr("You are not allowed to approve visitors for this flat.");
            return BackTo(returnUrl, nameof(Details), new { id });
        }

        var now = DateTime.UtcNow;
        var previous = v.StatusId;
        v.StatusId = approve ? VisitStatus.Accepted : VisitStatus.Rejected;
        v.UpdatedAtUtc = now;
        if (approve && string.IsNullOrEmpty(v.PassQrToken)) v.PassQrToken = Guid.NewGuid().ToString("N");
        Db.VisitorDecisions.Add(new VisitorDecision
        {
            VisitorRequestId = v.VisitorRequestId,
            Decision = approve ? DbValues.DecisionAccepted : DbValues.DecisionRejected,
            DecisionByUserId = uid,
            DecisionAtUtc = now,
            PreviousStatusId = previous,
            NewStatusId = v.StatusId,
            RequestSource = Source
        });
        await Db.SaveChangesAsync();

        var who = IsResident ? $"Flat {v.Flat.Label}" : $"{User.Identity!.Name} for flat {v.Flat.Label}";
        await _notify.ToStaffAsync(SocietyId, approve ? "Visitor approved" : "Visitor rejected",
            $"{who} {(approve ? "approved" : "rejected")} {v.VisitorName}.",
            approve ? "VISITOR_ACCEPTED" : "VISITOR_REJECTED", v.VisitorRequestId, wingId: v.Flat.WingId);

        await _audit.LogAsync(approve ? "VISITOR_APPROVED" : "VISITOR_REJECTED", "VisitorRequest", v.VisitorRequestId, $"{who} {(approve ? "approved" : "rejected")} {v.VisitorName} (flat {v.Flat.Label}).");
        FlashOk(approve ? "Visit approved." : "Visit rejected.");
        return BackTo(returnUrl, nameof(Details), new { id });
    }

    [Authorize(Roles = Roles.Staff), HttpPost]
    public async Task<IActionResult> CheckIn(long id, string? returnUrl)
    {
        var v = await (await VisitsAsync()).FirstOrDefaultAsync(x => x.VisitorRequestId == id);
        if (v == null) return NotFound();
        if (!VisitStatus.CanEnter(v.StatusId))
        {
            FlashErr("Only approved or pre-approved visitors can be checked in.");
            return RedirectToAction(nameof(Details), new { id });
        }
        var now = DateTime.UtcNow;
        if (v.ValidUntilUtc.HasValue && now > v.ValidUntilUtc.Value)
        {
            FlashErr("This pass has expired. Register the visitor again.");
            return RedirectToAction(nameof(Details), new { id });
        }

        Db.VisitorGateEntries.Add(new VisitorGateEntry { VisitorRequestId = v.VisitorRequestId, EntryRecordedByUserId = UserId, EntryAtUtc = now });
        v.StatusId = VisitStatus.Entered;
        v.UpdatedAtUtc = now;
        await Db.SaveChangesAsync();

        await _notify.ToFlatAsync(v.FlatId, "Visitor checked in", $"{v.VisitorName} entered at {Ui.Tm(now)}.", "VISITOR_ENTERED", v.VisitorRequestId);
        await _audit.LogAsync("VISITOR_CHECKED_IN", "VisitorRequest", v.VisitorRequestId, $"{v.VisitorName} checked in (flat {v.Flat.Label}).");
        FlashOk("Checked in.");
        return BackTo(returnUrl, nameof(Details), new { id });
    }

    [Authorize(Roles = Roles.Staff), HttpPost]
    public async Task<IActionResult> CheckOut(long id, string? returnUrl)
    {
        var v = await (await VisitsAsync()).FirstOrDefaultAsync(x => x.VisitorRequestId == id);
        if (v == null) return NotFound();
        if (v.StatusId != VisitStatus.Entered)
        {
            FlashErr("This visitor is not inside.");
            return BackTo(returnUrl, nameof(Details), new { id });
        }

        var now = DateTime.UtcNow;
        var entry = await Db.VisitorGateEntries.Where(e => e.VisitorRequestId == id && e.ExitAtUtc == null)
            .OrderByDescending(e => e.EntryAtUtc).FirstOrDefaultAsync();
        if (entry != null) { entry.ExitAtUtc = now; entry.ExitRecordedByUserId = UserId; }
        v.StatusId = VisitStatus.Exited;
        v.UpdatedAtUtc = now;
        await Db.SaveChangesAsync();

        await _notify.ToFlatAsync(v.FlatId, "Visitor checked out", $"{v.VisitorName} left at {Ui.Tm(now)}.", "VISITOR_EXITED", v.VisitorRequestId);
        await _audit.LogAsync("VISITOR_CHECKED_OUT", "VisitorRequest", v.VisitorRequestId, $"{v.VisitorName} checked out (flat {v.Flat.Label}).");
        FlashOk("Checked out.");
        return BackTo(returnUrl, nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Cancel(long id, string? returnUrl)
    {
        var v = await (await VisitsAsync()).FirstOrDefaultAsync(x => x.VisitorRequestId == id);
        if (v == null) return NotFound();
        if (!VisitStatus.CanCancel(v.StatusId))
        {
            FlashErr("Only visits that have not started can be cancelled.");
            return BackTo(returnUrl, nameof(Details), new { id });
        }

        var now = DateTime.UtcNow;
        var before = v.StatusId;
        v.StatusId = VisitStatus.Cancelled;
        v.CancelledAtUtc = now;
        v.CancellationReason = IsResident ? "Cancelled by resident" : "Cancelled by security";
        v.UpdatedAtUtc = now;
        Db.VisitorDecisions.Add(new VisitorDecision
        {
            VisitorRequestId = v.VisitorRequestId, Decision = DbValues.DecisionCancelled, DecisionByUserId = UserId,
            DecisionAtUtc = now, PreviousStatusId = before, NewStatusId = VisitStatus.Cancelled,
            RequestSource = Source
        });
        await Db.SaveChangesAsync();

        if (IsResident)
            await _notify.ToStaffAsync(SocietyId, "Visit cancelled", $"Flat {v.Flat.Label} cancelled the visit of {v.VisitorName}.", "VISITOR_CANCELLED", v.VisitorRequestId, wingId: v.Flat.WingId);
        else
            await _notify.ToFlatAsync(v.FlatId, "Visit cancelled", $"The entry for {v.VisitorName} was cancelled by security.", "VISITOR_CANCELLED", v.VisitorRequestId);

        await _audit.LogAsync("VISITOR_CANCELLED", "VisitorRequest", v.VisitorRequestId, $"Visit of {v.VisitorName} cancelled (flat {v.Flat.Label}).");
        FlashOk("Entry cancelled.");
        return BackTo(returnUrl, nameof(Details), new { id });
    }

    private static byte[]? ParsePhoto(string data)
    {
        var marker = data.IndexOf("base64,", StringComparison.Ordinal);
        if (marker < 0) return null;
        var header = data[..marker];
        var ext = header.StartsWith("data:image/jpeg", StringComparison.Ordinal) ? "jpg"
                : header.StartsWith("data:image/png", StringComparison.Ordinal) ? "png" : null;
        if (ext == null) return null;

        byte[] bytes;
        try { bytes = Convert.FromBase64String(data[(marker + 7)..]); }
        catch (FormatException) { return null; }
        if (bytes.Length < 4 || bytes.Length > 3 * 1024 * 1024) return null;

        var isJpeg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        var isPng = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
        if ((ext == "jpg" && !isJpeg) || (ext == "png" && !isPng)) return null;
        return bytes;
    }
}
