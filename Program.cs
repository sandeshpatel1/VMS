using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connection = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connection))
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection is not set. Use 'dotnet user-secrets set' (development) or an environment variable (production).");

builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlServer(connection));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<AuditService>();

Passwords.HashNewPasswords = builder.Configuration.GetValue<bool>("Auth:HashPasswords");

builder.Services.AddControllersWithViews(o =>
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

// Camera photos arrive as base64 text in a form field.
builder.Services.Configure<FormOptions>(o => o.ValueLengthLimit = 6 * 1024 * 1024);

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Account/AccessDenied";
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
        o.Cookie.Name = "Dwaarix.Auth";
        o.Cookie.HttpOnly = true;
        // A user who is blocked or switched off is signed out on the next request.
        o.Events.OnValidatePrincipal = async ctx =>
        {
            var id = ctx.Principal?.UserId() ?? 0;
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var ok = await db.Users.AsNoTracking().AnyAsync(u => u.UserId == id && u.IsActive && !u.IsBlocked);
            if (!ok)
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });

// Every page needs a signed-in user unless it is marked [AllowAnonymous].
builder.Services.AddAuthorization(o =>
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();
Tz.Accessor = app.Services.GetRequiredService<IHttpContextAccessor>();

// The app only reads and writes existing tables. It does not create or change anything in the database.
using (var scope = app.Services.CreateScope())
{
    try
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await db.Database.CanConnectAsync())
            app.Logger.LogError("Cannot connect to the database. Check ConnectionStrings:DefaultConnection.");
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Database check failed. Check ConnectionStrings:DefaultConnection.");
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
