using System.Diagnostics;
using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

public class HomeController : AppController
{
    public HomeController(AppDbContext db) : base(db) { }

    public async Task<IActionResult> Index()
    {
        var sid = SocietyId;
        var nowUtc = DateTime.UtcNow;
        var todayStart = Tz.ToUtc(Tz.Today);
        var tomorrow = todayStart.AddDays(1);

        ViewBag.NoWings = IsWatchman && (await MyWingIdsAsync()).Count == 0;
        var visits = await VisitsAsync();
        var deliveries = await DeliveriesAsync();

        var vm = new DashboardVM
        {
            Inside = await visits.CountAsync(v => v.StatusId == VisitStatus.Entered),
            TodayCount = await visits.CountAsync(v => v.SubmittedAtUtc >= todayStart && v.SubmittedAtUtc < tomorrow),
            Pending = await visits.CountAsync(v => v.StatusId == VisitStatus.Pending),
            ActivePre = await visits.CountAsync(v => v.StatusId == VisitStatus.Preapproved && v.ValidUntilUtc >= nowUtc),
            Uncollected = await deliveries.CountAsync(d => d.ExitAtUtc == null),
            OpenEmergencies = await Db.EmergencyAlerts.CountAsync(e => e.SocietyId == sid && !e.IsResolved),
            PendingList = await visits.Where(v => v.StatusId == VisitStatus.Pending)
                .OrderBy(v => v.SubmittedAtUtc).Take(5).ToListAsync(),
            InsideList = await visits.Where(v => v.StatusId == VisitStatus.Entered).Include(v => v.GateEntries)
                .OrderByDescending(v => v.SubmittedAtUtc).Take(5).ToListAsync()
        };
        await MarkPhotosAsync(vm.PendingList.Concat(vm.InsideList).ToList());
        return View(vm);
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View(model: Activity.Current?.Id ?? HttpContext.TraceIdentifier);
}
