using DwaarixVMS.Data;
using DwaarixVMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

/// <summary>Read-only directory of residents (dwaarix_FlatResidents). Admins add and edit residents under Users and roles.</summary>
[Authorize(Roles = Roles.Staff)]
public class ResidentsController : AppController
{
    public ResidentsController(AppDbContext db) : base(db) { }

    public async Task<IActionResult> Index(string? q)
    {
        var sid = SocietyId;
        var query = Db.FlatResidents.Include(r => r.Flat).ThenInclude(f => f.Wing).Include(r => r.User)
            .Where(r => r.Flat.SocietyId == sid);
        if (User.IsInRole(Roles.Watchman))
        {
            var uid = UserId;
            var wings = await Db.WatchmanWings.Where(w => w.WatchmanUserId == uid).Select(w => w.WingId).ToListAsync();
            query = query.Where(r => r.Flat.WingId.HasValue && wings.Contains(r.Flat.WingId.Value));
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            query = query.Where(r => r.Flat.FlatNumber.Contains(q) || r.User.FullName.Contains(q) ||
                                     (r.User.MobileNumber != null && r.User.MobileNumber.Contains(q)));
        }
        ViewBag.Q = q;
        return View(await query.OrderBy(r => r.Flat.FlatNumber).ThenBy(r => r.User.FullName).Take(500).ToListAsync());
    }
}
