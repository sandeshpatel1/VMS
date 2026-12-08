using System.Security.Claims;
using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using DwaarixVMS.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Controllers;

public class AccountController : AppController
{
    private readonly ILogger<AccountController> _log;
    private readonly AuditService _audit;
    public AccountController(AppDbContext db, ILogger<AccountController> log, AuditService audit) : base(db) { _log = log; _audit = audit; }

    [AllowAnonymous, HttpGet]
    public IActionResult Login(string? returnUrl)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        ViewBag.ReturnUrl = returnUrl;
        return View(new LoginVM());
    }

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Login(LoginVM vm, string? returnUrl)
    {
        ViewBag.ReturnUrl = returnUrl;
        if (!ModelState.IsValid) return View(vm);

        var username = vm.Username.Trim();
        var user = await Db.Users.Include(u => u.Role).FirstOrDefaultAsync(u => u.UserName == username);
        if (user == null || !user.IsActive || user.IsBlocked || !Passwords.Verify(vm.Password, user.Password))
        {
            await _audit.LogAsync("LOGIN_FAILED", "User", user?.UserId, "Failed sign-in for username '" + (username.Length > 50 ? username[..50] : username) + "'.", user?.UserId, user?.SocietyId);
            ModelState.AddModelError("", "The username or password is wrong, or the account is switched off.");
            return View(vm);
        }

        // The society comes from the user's own record. It is never chosen on screen.
        var society = await Db.Societies.FirstOrDefaultAsync(s => s.SocietyId == user.SocietyId);
        if (society == null || !society.IsActive)
        {
            ModelState.AddModelError("", "Your society is switched off. Ask the society admin.");
            return View(vm);
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, Roles.FromCode(user.Role.RoleCode)),
            new("SocietyId", society.SocietyId.ToString()),
            new("SocietyName", society.SocietyName),
            new("TimeZoneId", society.TimeZoneId ?? "Asia/Kolkata")
        };

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { IsPersistent = vm.RememberMe, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(vm.RememberMe ? 72 : 8) });

        try
        {
            user.LastLoginAtUtc = DateTime.UtcNow;
            if (Passwords.HashNewPasswords && !Passwords.IsHashed(user.Password)) user.Password = Passwords.Hash(vm.Password);
            await Db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) { _log.LogWarning(ex, "Could not update last login for user {UserId}", user.UserId); }

        await _audit.LogAsync("LOGIN_SUCCEEDED", "User", user.UserId, "Signed in.", user.UserId, society.SocietyId);
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet] public IActionResult ChangePassword() => View(new ChangePasswordVM());

    [HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordVM vm)
    {
        if (!ModelState.IsValid) return View(vm);
        var user = await Db.Users.FindAsync(UserId);
        if (user == null || !Passwords.Verify(vm.CurrentPassword, user.Password))
        {
            ModelState.AddModelError(nameof(vm.CurrentPassword), "Your current password is not correct");
            return View(vm);
        }
        user.Password = Passwords.Store(vm.NewPassword);
        user.UpdatedAtUtc = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        await _audit.LogAsync("PASSWORD_CHANGED", "User", user.UserId, "Password changed by the user.");
        FlashOk("Password changed.");
        return RedirectToAction("Index", "Home");
    }

    [AllowAnonymous] public IActionResult AccessDenied() => View();
}
