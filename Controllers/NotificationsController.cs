using DwaarixVMS.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

public class NotificationsController : AppController
{
    public NotificationsController(AppDbContext db) : base(db) { }

    public async Task<IActionResult> Index()
    {
        var uid = UserId;
        var items = await Db.Notifications.Include(n => n.Kind).Where(n => n.RecipientUserId == uid)
            .OrderByDescending(n => n.CreatedAtUtc).Take(100).ToListAsync();
        return View(items);
    }

    /// <summary>Small HTML fragment for the top-bar notification tray (latest 5).</summary>
    [HttpGet]
    public async Task<IActionResult> Tray()
    {
        var uid = UserId;
        var items = await Db.Notifications.Include(n => n.Kind).Where(n => n.RecipientUserId == uid)
            .OrderByDescending(n => n.CreatedAtUtc).Take(5).ToListAsync();
        ViewBag.Unread = await Db.Notifications.CountAsync(n => n.RecipientUserId == uid && !n.IsRead);
        return PartialView("_Tray", items);
    }

    [HttpPost]
    public async Task<IActionResult> MarkAllRead()
    {
        var uid = UserId;
        var now = DateTime.UtcNow;
        var unread = await Db.Notifications.Where(n => n.RecipientUserId == uid && !n.IsRead).ToListAsync();
        foreach (var n in unread) { n.IsRead = true; n.ReadAtUtc = now; }
        await Db.SaveChangesAsync();
        if (Request.Headers["X-Requested-With"] == "fetch") return NoContent();   // called from the tray
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> MarkRead(long id)
    {
        var uid = UserId;
        var n = await Db.Notifications.FirstOrDefaultAsync(x => x.NotificationId == id && x.RecipientUserId == uid);
        if (n != null) { n.IsRead = true; n.ReadAtUtc = DateTime.UtcNow; await Db.SaveChangesAsync(); }
        return RedirectToAction(nameof(Index));
    }
}
