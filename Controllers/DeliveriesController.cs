using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using DwaarixVMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

public class DeliveriesController : AppController
{
    private readonly NotificationService _notify;
    private readonly AuditService _audit;
    public DeliveriesController(AppDbContext db, NotificationService notify, AuditService audit) : base(db) { _notify = notify; _audit = audit; }

    public async Task<IActionResult> Index(string? q, bool pendingOnly = false)
    {
        var query = await DeliveriesAsync();
        if (pendingOnly) query = query.Where(d => d.ExitAtUtc == null);
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            query = query.Where(d => d.DeliveryPersonName.Contains(q) || d.CompanyService.Contains(q) || d.Flat.FlatNumber.Contains(q));
        }
        ViewBag.Q = q;
        ViewBag.PendingOnly = pendingOnly;
        return View(await query.OrderByDescending(d => d.EntryAtUtc).Take(200).ToListAsync());
    }

    [Authorize(Roles = Roles.Staff), HttpGet]
    public async Task<IActionResult> Create()
    {
        await LoadFlatsAsync();
        return View(new DeliveryVM());
    }

    [Authorize(Roles = Roles.Staff), HttpPost]
    public async Task<IActionResult> Create(DeliveryVM vm)
    {
        var sid = SocietyId;
        Flat? flat = null;
        if (vm.FlatId.HasValue)
        {
            flat = await (await UsableFlatsAsync()).Include(f => f.Wing)
                .FirstOrDefaultAsync(f => f.FlatId == vm.FlatId.Value);
            if (flat == null) ModelState.AddModelError(nameof(vm.FlatId), "This flat is not available");
        }
        if (!ModelState.IsValid)
        {
            await LoadFlatsAsync();
            return View(vm);
        }

        var now = DateTime.UtcNow;
        var d = new DeliveryEntry
        {
            SocietyId = sid,
            FlatId = flat!.FlatId,
            DeliveryPersonName = vm.PersonName.Trim(),
            MobileNumber = vm.Mobile,
            CompanyService = vm.Company,
            Remarks = string.IsNullOrWhiteSpace(vm.Remarks) ? null : vm.Remarks.Trim(),
            DeliveryStatus = DbValues.DeliveryEntered,
            ApprovalStatus = DbValues.DeliveryApproved,
            EntryRecordedByUserId = UserId,
            EntryAtUtc = now,
            CreatedAtUtc = now
        };
        Db.DeliveryEntries.Add(d);
        await Db.SaveChangesAsync();

        await _notify.ToFlatAsync(d.FlatId, "Delivery arrived", $"{d.CompanyService} delivery by {d.DeliveryPersonName} is at the gate.",
            "DELIVERY", deliveryId: d.DeliveryEntryId);
        await _audit.LogAsync("DELIVERY_RECORDED", "DeliveryEntry", d.DeliveryEntryId, $"{d.CompanyService} delivery by {d.DeliveryPersonName} for flat {flat.Label}.");
        FlashOk("Delivery saved and the resident has been told.");
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = Roles.Staff), HttpPost]
    public async Task<IActionResult> Collect(long id)
    {
        var d = await (await DeliveriesAsync()).FirstOrDefaultAsync(x => x.DeliveryEntryId == id);
        if (d == null) return NotFound();
        if (d.ExitAtUtc == null)
        {
            d.ExitAtUtc = DateTime.UtcNow;
            d.ExitRecordedByUserId = UserId;
            d.DeliveryStatus = DbValues.DeliveryExited;
            await Db.SaveChangesAsync();
            await _audit.LogAsync("DELIVERY_COLLECTED", "DeliveryEntry", d.DeliveryEntryId, $"{d.CompanyService} delivery for flat {d.Flat.Label} collected.");
            FlashOk("Marked as collected.");
        }
        return RedirectToAction(nameof(Index));
    }
}
