using DwaarixVMS.Models;
using Microsoft.EntityFrameworkCore;

namespace DwaarixVMS.Data;

/// <summary>Maps the app onto the existing dwaarix_* tables. The app never creates or alters tables.</summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Society> Societies => Set<Society>();
    public DbSet<SocietyWing> Wings => Set<SocietyWing>();
    public DbSet<Flat> Flats => Set<Flat>();
    public DbSet<RoleMaster> RoleMasters => Set<RoleMaster>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<FlatResident> FlatResidents => Set<FlatResident>();
    public DbSet<VisitorRequest> VisitorRequests => Set<VisitorRequest>();
    public DbSet<VisitorDecision> VisitorDecisions => Set<VisitorDecision>();
    public DbSet<VisitorGateEntry> VisitorGateEntries => Set<VisitorGateEntry>();
    public DbSet<DeliveryEntry> DeliveryEntries => Set<DeliveryEntry>();
    public DbSet<EmergencyAlert> EmergencyAlerts => Set<EmergencyAlert>();
    public DbSet<NotificationType> NotificationTypes => Set<NotificationType>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<WatchmanWing> WatchmanWings => Set<WatchmanWing>();
    public DbSet<AccountStatusHistory> AccountStatusHistories => Set<AccountStatusHistory>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Society>(e => { e.ToTable("dwaarix_SocietyMaster"); e.HasKey(x => x.SocietyId); });
        b.Entity<SocietyWing>(e => { e.ToTable("dwaarix_SocietyWings"); e.HasKey(x => x.WingId); });
        b.Entity<RoleMaster>(e => { e.ToTable("dwaarix_RolesMaster"); e.HasKey(x => x.RoleId); });

        b.Entity<Flat>(e =>
        {
            e.ToTable("dwaarix_FlatsMaster"); e.HasKey(x => x.FlatId);
            e.HasOne(x => x.Wing).WithMany().HasForeignKey(x => x.WingId);
        });

        b.Entity<AppUser>(e =>
        {
            e.ToTable("dwaarix_UsersMaster"); e.HasKey(x => x.UserId);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId);
        });

        b.Entity<FlatResident>(e =>
        {
            e.ToTable("dwaarix_FlatResidents"); e.HasKey(x => x.FlatResidentId);
            e.HasOne(x => x.Flat).WithMany().HasForeignKey(x => x.FlatId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<VisitorRequest>(e =>
        {
            e.ToTable("dwaarix_VisitorRequests"); e.HasKey(x => x.VisitorRequestId);
            e.HasOne(x => x.Flat).WithMany().HasForeignKey(x => x.FlatId);
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedByUserId);
            e.HasOne(x => x.Preapprover).WithMany().HasForeignKey(x => x.PreapprovedByUserId);
        });

        b.Entity<VisitorDecision>(e =>
        {
            e.ToTable("dwaarix_VisitorDecisions"); e.HasKey(x => x.VisitorDecisionId);
            e.HasOne(x => x.Request).WithMany(r => r.Decisions).HasForeignKey(x => x.VisitorRequestId);
            e.HasOne(x => x.DecisionBy).WithMany().HasForeignKey(x => x.DecisionByUserId);
        });

        b.Entity<VisitorGateEntry>(e =>
        {
            e.ToTable("dwaarix_VisitorGateEntries"); e.HasKey(x => x.VisitorGateEntryId);
            e.HasOne(x => x.Request).WithMany(r => r.GateEntries).HasForeignKey(x => x.VisitorRequestId);
        });

        b.Entity<DeliveryEntry>(e =>
        {
            e.ToTable("dwaarix_DeliveryEntries"); e.HasKey(x => x.DeliveryEntryId);
            e.HasOne(x => x.Flat).WithMany().HasForeignKey(x => x.FlatId);
        });

        b.Entity<EmergencyAlert>(e =>
        {
            e.ToTable("dwaarix_EmergencyAlerts"); e.HasKey(x => x.EmergencyAlertId);
            e.HasOne(x => x.RaisedBy).WithMany().HasForeignKey(x => x.RaisedByUserId);
        });

        b.Entity<NotificationType>(e => { e.ToTable("dwaarix_NotificationTypes"); e.HasKey(x => x.NotificationTypeId); });

        b.Entity<Notification>(e =>
        {
            e.ToTable("dwaarix_Notifications"); e.HasKey(x => x.NotificationId);
            e.HasOne(x => x.Kind).WithMany().HasForeignKey(x => x.NotificationTypeId);
        });

        b.Entity<WatchmanWing>(e => { e.ToTable("dwaarix_WatchmanWings"); e.HasKey(x => new { x.WatchmanUserId, x.WingId }); });
        b.Entity<AccountStatusHistory>(e => { e.ToTable("dwaarix_AccountStatusHistory"); e.HasKey(x => x.AccountStatusHistoryId); });
        b.Entity<AuditLog>(e => { e.ToTable("dwaarix_AuditLogs"); e.HasKey(x => x.AuditLogId); });

        foreach (var fk in b.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }
}
