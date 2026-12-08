using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using DwaarixVMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

public class EmergencyController : AppController
{
    private readonly NotificationService _notify;
    private readonly AuditService _audit;
    public EmergencyController(AppDbContext db, NotificationService notify, AuditService audit) : base(db) { _notify = notify; _audit = audit; }

    private async Task LoadAlertsAsync()
    {
        var sid = SocietyId;
        ViewBag.Alerts = await Db.EmergencyAlerts.Include(e => e.RaisedBy).Where(e => e.SocietyId == sid)
            .OrderBy(e => e.IsResolved).ThenByDescending(e => e.RaisedAtUtc).Take(30).ToListAsync();
    }

    public async Task<IActionResult> Index()
    {
        await LoadAlertsAsync();
        return View(new EmergencyVM());
    }

    [HttpPost]
    public async Task<IActionResult> Raise(EmergencyVM vm)
    {
        if (!ModelState.IsValid)
        {
            await LoadAlertsAsync();
            return View("Index", vm);
        }

        var e = new EmergencyAlert
        {
            SocietyId = SocietyId,
            AlertType = vm.Type,
            Message = vm.Message.Trim(),
            RaisedByUserId = UserId,
            RaisedAtUtc = DateTime.UtcNow
        };
        Db.EmergencyAlerts.Add(e);
        await Db.SaveChangesAsync();

        var who = IsResident ? "A resident" : "Security";
        await _notify.ToSocietyAsync(SocietyId, $"Emergency: {e.AlertType}", $"{who} raised an alert. {e.Message}", "EMERGENCY");
        await _audit.LogAsync("EMERGENCY_RAISED", "EmergencyAlert", e.EmergencyAlertId, $"{e.AlertType}: {e.Message}");
        FlashOk("Emergency alert sent to everyone.");
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = Roles.Staff), HttpPost]
    public async Task<IActionResult> Resolve(long id)
    {
        var sid = SocietyId;
        var e = await Db.EmergencyAlerts.FirstOrDefaultAsync(x => x.EmergencyAlertId == id && x.SocietyId == sid);
        if (e == null) return NotFound();
        if (!e.IsResolved)
        {
            e.IsResolved = true;
            e.ResolvedAtUtc = DateTime.UtcNow;
            e.ResolvedByUserId = UserId;
            await Db.SaveChangesAsync();
            await _notify.ToSocietyAsync(sid, "Emergency resolved", $"The {e.AlertType} alert has been resolved.", "EMERGENCY");
            await _audit.LogAsync("EMERGENCY_RESOLVED", "EmergencyAlert", e.EmergencyAlertId, $"{e.AlertType} alert resolved.");
            FlashOk("Alert marked as resolved.");
        }
        return RedirectToAction(nameof(Index));
    }
}
