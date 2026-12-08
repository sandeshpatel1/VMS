using DwaarixVMS.Data;
using DwaarixVMS.Helpers;
using DwaarixVMS.Models;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Services;

/// <summary>Writes rows to dwaarix_AuditLogs. A failure here is logged and never stops the action that was audited.</summary>
public class AuditService
{
    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly ILogger<AuditService> _log;

    public AuditService(AppDbContext db, IHttpContextAccessor http, ILogger<AuditService> log)
    {
        _db = db; _http = http; _log = log;
    }

    public async Task LogAsync(string action, string entityType, object? entityId, string? description,
        long? actorUserId = null, int? societyId = null)
    {
        try
        {
            var ctx = _http.HttpContext;
            var actor = actorUserId;
            var society = societyId;
            if (ctx != null)
            {
                if (actor == null && ctx.User.UserId() > 0) actor = ctx.User.UserId();
                if (society == null && ctx.User.SocietyId() > 0) society = ctx.User.SocietyId();
            }
            _db.AuditLogs.Add(new AuditLog
            {
                SocietyId = society,
                ActorUserId = actor,
                ActionCode = action,
                EntityType = entityType,
                EntityId = entityId?.ToString(),
                Description = Cut(description, 1000),
                IpAddress = Cut(ctx?.Connection.RemoteIpAddress?.ToString(), 45),
                CorrelationId = Cut(ctx?.TraceIdentifier, 100),
                CreatedAtUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not write audit entry {Action}", action);
            foreach (var e in _db.ChangeTracker.Entries<AuditLog>().Where(e => e.State == EntityState.Added).ToList())
                e.State = EntityState.Detached;
        }
    }

    private static string? Cut(string? s, int max) => s == null ? null : s.Length <= max ? s : s[..max];
}
