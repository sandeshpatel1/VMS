using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

[Authorize]
public abstract class AppController : Controller
{
    protected readonly AppDbContext Db;
    protected AppController(AppDbContext db) => Db = db;

    protected bool IsResident => User.IsInRole(Roles.Resident);
    protected bool IsWatchman => User.IsInRole(Roles.Watchman);
    protected string CurrentRole => User.IsInRole(Roles.Admin) ? Roles.Admin : User.IsInRole(Roles.Watchman) ? Roles.Watchman : Roles.Resident;
    /// <summary>Value written to RequestSource: the website plus the role of the signed-in user.</summary>
    protected string Source => DbValues.SourceFor(CurrentRole);
    /// <summary>The society of the signed-in user, taken from the login. Every query is limited to it.</summary>
    protected int SocietyId => User.SocietyId();
    protected long UserId => User.UserId();

    private List<long>? _myFlats;

    /// <summary>Flats the signed-in resident lives in.</summary>
    protected async Task<List<long>> MyFlatIdsAsync()
    {
        if (_myFlats != null) return _myFlats;
        var uid = UserId; var sid = SocietyId;
        return _myFlats = await Db.FlatResidents
            .Where(r => r.UserId == uid && r.IsActive && r.Flat.SocietyId == sid)
            .Select(r => r.FlatId).Distinct().ToListAsync();
    }

    private List<long>? _myWings;

    /// <summary>Wings a watchman is assigned to (dwaarix_WatchmanWings). A watchman sees nothing outside them.</summary>
    protected async Task<List<long>> MyWingIdsAsync()
    {
        if (_myWings != null) return _myWings;
        var uid = UserId;
        return _myWings = await Db.WatchmanWings.Where(w => w.WatchmanUserId == uid).Select(w => w.WingId).ToListAsync();
    }

    /// <summary>Flats that can receive visitors and deliveries. Watchmen only get flats in their wings.</summary>
    protected async Task<IQueryable<Flat>> UsableFlatsAsync()
    {
        var sid = SocietyId;
        IQueryable<Flat> q = Db.Flats.Where(f => f.SocietyId == sid && f.IsActive && !f.IsSuspended);
        if (IsWatchman)
        {
            var wings = await MyWingIdsAsync();
            q = q.Where(f => f.WingId.HasValue && wings.Contains(f.WingId.Value));
        }
        return q;
    }

    /// <summary>Visits of this society. Residents only see visits to their own flats.</summary>
    protected async Task<IQueryable<VisitorRequest>> VisitsAsync()
    {
        var sid = SocietyId;
        IQueryable<VisitorRequest> q = Db.VisitorRequests.Where(v => v.SocietyId == sid)
            .Include(v => v.Flat).ThenInclude(f => f.Wing);
        if (IsResident)
        {
            var flats = await MyFlatIdsAsync();
            q = q.Where(v => flats.Contains(v.FlatId));
        }
        if (IsWatchman)
        {
            var wings = await MyWingIdsAsync();
            q = q.Where(v => v.Flat.WingId.HasValue && wings.Contains(v.Flat.WingId.Value));
        }
        return q;
    }

    protected async Task<IQueryable<DeliveryEntry>> DeliveriesAsync()
    {
        var sid = SocietyId;
        IQueryable<DeliveryEntry> q = Db.DeliveryEntries.Where(d => d.SocietyId == sid)
            .Include(d => d.Flat).ThenInclude(f => f.Wing);
        if (IsResident)
        {
            var flats = await MyFlatIdsAsync();
            q = q.Where(d => flats.Contains(d.FlatId));
        }
        if (IsWatchman)
        {
            var wings = await MyWingIdsAsync();
            q = q.Where(d => d.Flat.WingId.HasValue && wings.Contains(d.Flat.WingId.Value));
        }
        return q;
    }

    /// <summary>Fills ViewBag.Flats with "A-501 - Resident name" options for the flat pickers.</summary>
    protected async Task LoadFlatsAsync(bool onlyMine = false)
    {
        var sid = SocietyId;
        IQueryable<Flat> q = (await UsableFlatsAsync()).Include(f => f.Wing);
        if (onlyMine)
        {
            var mine = await MyFlatIdsAsync();
            q = q.Where(f => mine.Contains(f.FlatId));
        }
        var flats = await q.ToListAsync();
        var ids = flats.Select(f => f.FlatId).ToList();
        var owners = await Db.FlatResidents.Where(r => ids.Contains(r.FlatId) && r.IsActive)
            .OrderByDescending(r => r.IsPrimaryOwner)
            .Select(r => new { r.FlatId, r.User.FullName }).ToListAsync();
        var nameByFlat = owners.GroupBy(o => o.FlatId).ToDictionary(g => g.Key, g => g.First().FullName);

        ViewBag.Flats = flats.OrderBy(f => f.Label, StringComparer.OrdinalIgnoreCase)
            .Select(f => new SelectListItem(
                nameByFlat.TryGetValue(f.FlatId, out var n) ? f.Label + " - " + n : f.Label,
                f.FlatId.ToString()))
            .ToList();
    }

    /// <summary>Sets HasPhoto on each visit without loading the photo bytes.</summary>
    protected async Task MarkPhotosAsync(IReadOnlyCollection<VisitorRequest> list)
    {
        if (list.Count == 0) return;
        var ids = string.Join(",", list.Select(v => v.VisitorRequestId));   // numbers only, so safe to inline
#pragma warning disable EF1002
        var have = await Db.Database.SqlQueryRaw<long>(
            "SELECT VisitorRequestId AS [Value] FROM dbo.dwaarix_VisitorRequests WHERE VisitorPhoto IS NOT NULL AND VisitorRequestId IN (" + ids + ")")
            .ToListAsync();
#pragma warning restore EF1002
        var set = have.ToHashSet();
        foreach (var v in list) v.HasPhoto = set.Contains(v.VisitorRequestId);
    }

    protected void FlashOk(string message) => TempData["Success"] = message;
    protected void FlashErr(string message) => TempData["Error"] = message;

    protected IActionResult BackTo(string? returnUrl, string action, object? routeValues = null) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? (IActionResult)LocalRedirect(returnUrl)
            : RedirectToAction(action, routeValues);
}
