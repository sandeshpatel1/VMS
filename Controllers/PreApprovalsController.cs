using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using DwaarixVMS.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

/// <summary>
/// A pre-approval is a dwaarix_VisitorRequests row with StatusId 4 (Preapproved), PreapprovedByUserId and ValidUntilUtc.
/// Check-in and cancel use the normal visitor actions.
/// </summary>
public class PreApprovalsController : AppController
{
    private readonly NotificationService _notify;
    private readonly AuditService _audit;
    public PreApprovalsController(AppDbContext db, NotificationService notify, AuditService audit) : base(db) { _notify = notify; _audit = audit; }

    public async Task<IActionResult> Index(string? q, bool all = false)
    {
        var now = DateTime.UtcNow;
        var query = (await VisitsAsync()).Where(v => v.PreapprovedByUserId != null);
        if (!all) query = query.Where(p => p.StatusId == VisitStatus.Preapproved && p.ValidUntilUtc >= now);
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            var token = q.ToLowerInvariant();
            query = query.Where(p => p.VisitorName.Contains(q) || p.VisitorMobile.Contains(q) ||
                                     p.Flat.FlatNumber.Contains(q) ||
                                     (token.Length >= 6 && p.PassQrToken != null && p.PassQrToken.StartsWith(token)));
        }
        ViewBag.Q = q;
        ViewBag.All = all;
        return View(await query.OrderByDescending(p => p.SubmittedAtUtc).Take(200).ToListAsync());
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        await LoadFlatsAsync(IsResident);
        var vm = new PreApprovalVM();
        var now = Tz.Now;
        vm.ValidTill = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddDays(1);
        if (IsResident)
        {
            var mine = await MyFlatIdsAsync();
            if (mine.Count == 1) vm.FlatId = mine[0];
            ViewBag.ShowFlatPicker = mine.Count > 1;
        }
        else ViewBag.ShowFlatPicker = true;
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> Create(PreApprovalVM vm)
    {
        var sid = SocietyId; var uid = UserId;
        long flatId;
        if (IsResident)
        {
            var mine = await MyFlatIdsAsync();
            flatId = vm.FlatId ?? (mine.Count == 1 ? mine[0] : 0);
            if (!mine.Contains(flatId) ||
                !await Db.FlatResidents.AnyAsync(r => r.UserId == uid && r.FlatId == flatId && r.IsActive && r.CanApproveVisitors))
                ModelState.AddModelError(nameof(vm.FlatId), "You cannot pre-approve visitors for this flat");
        }
        else
        {
            if (vm.FlatId == null) ModelState.AddModelError(nameof(vm.FlatId), "Select the flat");
            flatId = vm.FlatId ?? 0;
        }

        var flat = await (await UsableFlatsAsync()).Include(f => f.Wing)
            .FirstOrDefaultAsync(f => f.FlatId == flatId);
        if (flat == null && ModelState.IsValid) ModelState.AddModelError(nameof(vm.FlatId), "This flat is not available");

        if (!ModelState.IsValid)
        {
            await LoadFlatsAsync(IsResident);
            ViewBag.ShowFlatPicker = !IsResident || (await MyFlatIdsAsync()).Count > 1;
            return View(vm);
        }

        var now = DateTime.UtcNow;
        var v = new VisitorRequest
        {
            SocietyId = sid,
            FlatId = flat!.FlatId,
            VisitorName = vm.VisitorName.Trim(),
            VisitorMobile = vm.Mobile,
            Purpose = vm.Category,
            StatusId = VisitStatus.Preapproved,
            RequestSource = Source,
            SubmittedAtUtc = now,
            CreatedByUserId = uid,
            PreapprovedByUserId = uid,
            PreapprovalAtUtc = now,
            ValidUntilUtc = Tz.ToUtc(vm.ValidTill),
            PassQrToken = Guid.NewGuid().ToString("N"),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        Db.VisitorRequests.Add(v);
        await Db.SaveChangesAsync();
        Db.VisitorDecisions.Add(new VisitorDecision
        {
            VisitorRequestId = v.VisitorRequestId, Decision = DbValues.DecisionPreapproved, DecisionByUserId = uid,
            DecisionAtUtc = now, PreviousStatusId = null, NewStatusId = VisitStatus.Preapproved, RequestSource = v.RequestSource!
        });
        await Db.SaveChangesAsync();

        await _notify.ToStaffAsync(sid, "Pre-approved visitor",
            $"{v.Purpose} - {v.VisitorName} for {flat.Label}, valid till {Ui.Dt(v.ValidUntilUtc)}.", "PREAPPROVAL", v.VisitorRequestId, wingId: flat.WingId);

        await _audit.LogAsync("PREAPPROVAL_CREATED", "VisitorRequest", v.VisitorRequestId, $"{v.VisitorName} pre-approved for flat {flat.Label} until {Ui.Dt(v.ValidUntilUtc)}.");
        FlashOk($"Pre-approval saved. Pass code: {Ui.PassCode(v.PassQrToken)}");
        return RedirectToAction(nameof(Index));
    }
}
