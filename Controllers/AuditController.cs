using DwaarixVMS.Data;
using DwaarixVMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

/// <summary>Read-only view of dwaarix_AuditLogs for the admin's own society.</summary>
[Authorize(Roles = Roles.Admin)]
public class AuditController : AppController
{
    public AuditController(AppDbContext db) : base(db) { }

    public async Task<IActionResult> Index(string? q)
    {
        var sid = SocietyId;
        var query = Db.AuditLogs.Where(a => a.SocietyId == sid);
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            query = query.Where(a => a.ActionCode.Contains(q) || (a.Description != null && a.Description.Contains(q)) || a.EntityType.Contains(q));
        }
        var logs = await query.OrderByDescending(a => a.CreatedAtUtc).Take(300).ToListAsync();
        var ids = logs.Where(a => a.ActorUserId != null).Select(a => a.ActorUserId!.Value).Distinct().ToList();
        ViewBag.Names = await Db.Users.Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.FullName);
        ViewBag.Q = q;
        return View(logs);
    }
}
