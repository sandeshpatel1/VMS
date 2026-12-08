using DwaarixVMS.Data;
using DwaarixVMS.Models;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Services;

/// <summary>Writes rows to dwaarix_Notifications. Type codes come from dwaarix_NotificationTypes.TypeCode.</summary>
public class NotificationService
{
    private readonly AppDbContext _db;
    private readonly ILogger<NotificationService> _log;

    public NotificationService(AppDbContext db, ILogger<NotificationService> log)
    {
        _db = db;
        _log = log;
    }

    /// <summary>Residents of one flat. approversOnly limits it to people with CanApproveVisitors.</summary>
    public async Task ToFlatAsync(long flatId, string title, string message, string typeCode,
        long? visitorId = null, long? deliveryId = null, bool approversOnly = false)
    {
        var q = _db.FlatResidents.Where(r => r.FlatId == flatId && r.IsActive && r.User.IsActive && !r.User.IsBlocked);
        if (approversOnly) q = q.Where(r => r.CanApproveVisitors);
        var ids = await q.Select(r => r.UserId).Distinct().ToListAsync();
        await AddAsync(ids, title, message, typeCode, visitorId, deliveryId);
    }

    /// <summary>Admins and watchmen of one society.</summary>
    public async Task ToStaffAsync(int societyId, string title, string message, string typeCode, long? visitorId = null, long? deliveryId = null, long? wingId = null)
    {
        var ids = await _db.Users
            .Where(u => u.SocietyId == societyId && u.IsActive && !u.IsBlocked &&
                        (u.Role.RoleCode == "ADMIN" ||
                         (u.Role.RoleCode == "WATCHMAN" &&
                          (wingId == null || _db.WatchmanWings.Any(w => w.WatchmanUserId == u.UserId && w.WingId == wingId)))))
            .Select(u => u.UserId).ToListAsync();
        await AddAsync(ids, title, message, typeCode, visitorId, deliveryId);
    }

    /// <summary>Everyone active in one society.</summary>
    public async Task ToSocietyAsync(int societyId, string title, string message, string typeCode)
    {
        var ids = await _db.Users.Where(u => u.SocietyId == societyId && u.IsActive && !u.IsBlocked)
            .Select(u => u.UserId).ToListAsync();
        await AddAsync(ids, title, message, typeCode, null, null);
    }

    private async Task AddAsync(List<long> userIds, string title, string message, string typeCode, long? visitorId, long? deliveryId)
    {
        if (userIds.Count == 0) return;

        var typeId = await _db.NotificationTypes.Where(t => t.TypeCode == typeCode && t.IsActive)
            .Select(t => (int?)t.NotificationTypeId).FirstOrDefaultAsync();
        if (typeId == null)
        {
            _log.LogWarning("Notification type {Code} is missing. Run Sql/01_dwaarix_additions.sql. Using the first active type.", typeCode);
            typeId = await _db.NotificationTypes.Where(t => t.IsActive).OrderBy(t => t.NotificationTypeId)
                .Select(t => (int?)t.NotificationTypeId).FirstOrDefaultAsync();
            if (typeId == null) return;
        }

        var now = DateTime.UtcNow;
        foreach (var id in userIds)
            _db.Notifications.Add(new Notification
            {
                RecipientUserId = id,
                NotificationTypeId = typeId.Value,
                Title = Trim(title, 200),
                Message = Trim(message, 1000),
                RelatedVisitorRequestId = visitorId,
                RelatedDeliveryEntryId = deliveryId,
                IsRead = false,
                CreatedAtUtc = now,
                DeliveryChannel = DbValues.ChannelInApp
            });
        await _db.SaveChangesAsync();
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
}
