using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using DwaarixVMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

[Authorize(Roles = Roles.Admin)]
public class UsersController : AppController
{
    private readonly AuditService _audit;
    public UsersController(AppDbContext db, AuditService audit) : base(db) => _audit = audit;

    public async Task<IActionResult> Index()
    {
        var sid = SocietyId;
        var users = await Db.Users.Include(u => u.Role).Where(u => u.SocietyId == sid)
            .OrderBy(u => u.RoleId).ThenBy(u => u.FullName).ToListAsync();
        var ids = users.Select(u => u.UserId).ToList();
        var links = await Db.FlatResidents.Include(r => r.Flat).ThenInclude(f => f.Wing)
            .Where(r => r.IsActive && ids.Contains(r.UserId)).ToListAsync();
        ViewBag.FlatsByUser = links.GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(r => r.Flat.Label)));
        return View(users);
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        await LoadFlatsAsync();
        return View("Form", new UserVM());
    }

    [HttpGet]
    public async Task<IActionResult> Edit(long id)
    {
        var sid = SocietyId;
        var u = await Db.Users.Include(x => x.Role).FirstOrDefaultAsync(x => x.UserId == id && x.SocietyId == sid);
        if (u == null) return NotFound();
        var link = await Db.FlatResidents.Where(r => r.UserId == id && r.IsActive)
            .OrderByDescending(r => r.CreatedAtUtc).FirstOrDefaultAsync();
        await LoadFlatsAsync();
        return View("Form", new UserVM
        {
            Id = u.UserId, FullName = u.FullName, Username = u.UserName, Role = u.RoleName, Mobile = u.MobileNumber ?? "",
            IsActive = u.IsActive, FlatId = link?.FlatId,
            IsPrimaryOwner = link?.IsPrimaryOwner ?? true, CanApproveVisitors = link?.CanApproveVisitors ?? true
        });
    }

    [HttpPost]
    public async Task<IActionResult> Save(UserVM vm)
    {
        var sid = SocietyId; var me = UserId;
        var username = vm.Username.Trim();

        // Login finds a user by username alone, so usernames must be unique across all societies.
        if (await Db.Users.AnyAsync(u => u.UserName == username && u.UserId != vm.Id))
            ModelState.AddModelError(nameof(vm.Username), "This username is taken");
        if (vm.Id == me && (!vm.IsActive || vm.Role != Roles.Admin))
            ModelState.AddModelError(nameof(vm.Role), "You cannot switch off or demote your own account");

        Flat? flat = null;
        if (vm.Role == Roles.Resident && vm.FlatId.HasValue)
        {
            flat = await Db.Flats.FirstOrDefaultAsync(f => f.FlatId == vm.FlatId.Value && f.SocietyId == sid && f.IsActive);
            if (flat == null) ModelState.AddModelError(nameof(vm.FlatId), "Select a valid flat");
        }

        var roleCode = Roles.ToCode(vm.Role);
        var roleId = await Db.RoleMasters.Where(r => r.RoleCode == roleCode && r.IsActive)
            .Select(r => (int?)r.RoleId).FirstOrDefaultAsync();
        if (roleId == null) ModelState.AddModelError(nameof(vm.Role), "This role is not set up in the database");

        if (!ModelState.IsValid)
        {
            await LoadFlatsAsync();
            return View("Form", vm);
        }

        var now = DateTime.UtcNow;
        AppUser? u;
        if (vm.Id == 0)
        {
            u = new AppUser { SocietyId = sid, Password = Passwords.Store(vm.Password!), CreatedAtUtc = now };
            Db.Users.Add(u);
        }
        else
        {
            u = await Db.Users.FirstOrDefaultAsync(x => x.UserId == vm.Id && x.SocietyId == sid);
            if (u == null) return NotFound();
            if (!string.IsNullOrWhiteSpace(vm.Password)) u.Password = Passwords.Store(vm.Password);
        }

        var statusChanged = vm.Id != 0 && u.IsActive != vm.IsActive;
        var wasActive = u.IsActive;
        u.FullName = vm.FullName.Trim();
        u.UserName = username;
        u.RoleId = roleId!.Value;
        u.MobileNumber = vm.Mobile;
        u.IsActive = vm.IsActive;
        u.UpdatedAtUtc = now;
        await Db.SaveChangesAsync();
        if (statusChanged)
            Db.AccountStatusHistories.Add(new AccountStatusHistory
            {
                UserId = u.UserId, PreviousIsActive = wasActive, NewIsActive = vm.IsActive,
                PreviousIsBlocked = u.IsBlocked, NewIsBlocked = u.IsBlocked,
                Reason = vm.IsActive ? "Switched on by admin" : "Switched off by admin", ChangedByUserId = me, ChangedAtUtc = now
            });

        // Residents are linked to their flat through dwaarix_FlatResidents.
        var links = await Db.FlatResidents.Where(r => r.UserId == u.UserId).ToListAsync();
        if (vm.Role == Roles.Resident && flat != null)
        {
            foreach (var l in links.Where(l => l.IsActive && l.FlatId != flat.FlatId)) l.IsActive = false;
            var link = links.FirstOrDefault(l => l.FlatId == flat.FlatId);
            if (link == null)
            {
                link = new FlatResident
                {
                    FlatId = flat.FlatId, UserId = u.UserId, RelationshipType = DbValues.Relationship,
                    AddedByUserId = me, CreatedAtUtc = now
                };
                Db.FlatResidents.Add(link);
            }
            link.IsActive = true;
            link.IsPrimaryOwner = vm.IsPrimaryOwner;
            link.CanApproveVisitors = vm.CanApproveVisitors;
        }
        else
        {
            foreach (var l in links.Where(l => l.IsActive)) l.IsActive = false;
        }
        await Db.SaveChangesAsync();

        await _audit.LogAsync(vm.Id == 0 ? "USER_CREATED" : "USER_UPDATED", "User", u.UserId, $"{u.FullName} ({u.UserName}), role {vm.Role}.");
        FlashOk(vm.Id == 0 ? "User created." : "User updated.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> SetBlock(long id, bool block, string? reason)
    {
        var sid = SocietyId; var me = UserId;
        var u = await Db.Users.FirstOrDefaultAsync(x => x.UserId == id && x.SocietyId == sid);
        if (u == null) return NotFound();
        if (id == me) { FlashErr("You cannot block your own account."); return RedirectToAction(nameof(Index)); }
        reason = reason?.Trim();
        if (block && string.IsNullOrEmpty(reason)) { FlashErr("Enter a reason for blocking."); return RedirectToAction(nameof(Index)); }
        if (reason != null && reason.Length > 500) reason = reason[..500];
        if (u.IsBlocked == block) return RedirectToAction(nameof(Index));

        var now = DateTime.UtcNow;
        Db.AccountStatusHistories.Add(new AccountStatusHistory
        {
            UserId = u.UserId, PreviousIsActive = u.IsActive, NewIsActive = u.IsActive,
            PreviousIsBlocked = u.IsBlocked, NewIsBlocked = block,
            Reason = block ? reason : "Unblocked", ChangedByUserId = me, ChangedAtUtc = now
        });
        u.IsBlocked = block;
        u.BlockReason = block ? reason : null;
        u.BlockedAtUtc = block ? now : null;
        u.BlockedByUserId = block ? me : null;
        u.UpdatedAtUtc = now;
        await Db.SaveChangesAsync();

        await _audit.LogAsync(block ? "USER_BLOCKED" : "USER_UNBLOCKED", "User", u.UserId,
            block ? $"{u.FullName} blocked. Reason: {reason}" : $"{u.FullName} unblocked.");
        FlashOk(block ? "User blocked. They are signed out on their next request." : "User unblocked.");
        return RedirectToAction(nameof(Index));
    }
}
