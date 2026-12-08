using System.ComponentModel.DataAnnotations.Schema;

namespace DwaarixVMS.Models;

public static class Rx
{
    public const string Mobile = @"^[6-9]\d{9}$";
    public const string Name = @"^[A-Za-z][A-Za-z .'\-]{1,99}$";
    public const string Password = @"^(?=.*[A-Za-z])(?=.*\d).{8,64}$";
}

public static class Roles
{
    public const string Admin = "Admin";
    public const string Watchman = "Watchman";
    public const string Resident = "Resident";   // dwaarix_RolesMaster code OWNER
    public const string Staff = "Admin,Watchman";
    public static readonly string[] All = { Admin, Resident, Watchman };

    public static string FromCode(string? code) => (code ?? "").ToUpperInvariant() switch
    {
        "ADMIN" => Admin,
        "WATCHMAN" => Watchman,
        _ => Resident
    };

    public static string ToCode(string role) => role switch
    {
        Admin => "ADMIN",
        Watchman => "WATCHMAN",
        _ => "OWNER"
    };
}

/// <summary>Ids from dwaarix_VisitorStatuses.</summary>
public static class VisitStatus
{
    public const int Pending = 1;
    public const int Accepted = 2;
    public const int Rejected = 3;
    public const int Preapproved = 4;
    public const int Entered = 5;
    public const int Exited = 6;
    public const int Cancelled = 7;
    public const int Expired = 8;
    public static readonly int[] All = { Pending, Accepted, Rejected, Preapproved, Entered, Exited, Cancelled, Expired };

    public static bool CanEnter(int s) => s is Accepted or Preapproved;
    public static bool HasPass(int s) => s is Accepted or Preapproved or Entered or Exited;
    public static bool CanCancel(int s) => s is Pending or Accepted or Preapproved;
}

/// <summary>
/// Text values the app writes into columns whose allowed values are not documented.
/// Run Sql/00_check_values.sql and change them here if your database or mobile app uses other words.
/// </summary>
public static class DbValues
{
    /// <summary>RequestSource for things done on the website: WEB_ADMIN, WEB_WATCHMAN or WEB_OWNER. The mobile apps use WATCHMAN_APP, OWNER_APP and QR_FORM.</summary>
    public static string SourceFor(string role) => role switch
    {
        Roles.Admin => "WEB_ADMIN",
        Roles.Watchman => "WEB_WATCHMAN",
        _ => "WEB_OWNER"
    };
    public const string DecisionAccepted = "ACCEPTED";  // dwaarix_VisitorDecisions.Decision
    public const string DecisionRejected = "REJECTED";
    public const string DecisionCancelled = "CANCELLED";
    public const string DecisionPreapproved = "PREAPPROVED";
    public const string DeliveryEntered = "ENTERED";    // dwaarix_DeliveryEntries.DeliveryStatus
    public const string DeliveryExited = "EXITED";
    public const string DeliveryApproved = "ACCEPTED";  // dwaarix_DeliveryEntries.ApprovalStatus
    public const string ChannelInApp = "IN_APP";        // dwaarix_Notifications.DeliveryChannel
    public const string Relationship = "Owner";         // dwaarix_FlatResidents.RelationshipType
}

public static class Lists
{
    public static readonly string[] Purposes = { "Guest", "Service", "Delivery", "Interview", "Maintenance", "Cab / Taxi", "Other" };
    public static readonly string[] Companies = { "Amazon", "Flipkart", "Swiggy", "Zomato", "Blinkit", "BigBasket", "Courier", "Other" };
    public static readonly string[] PreCategories = { "Guest", "Electrician", "Plumber", "Housekeeping", "Delivery Partner", "Cab / Taxi", "Cook", "Other" };
    public static readonly string[] EmergencyTypes = { "Medical", "Fire", "Security threat", "Lift / Power failure", "Other" };
}

public class Society
{
    public int SocietyId { get; set; }
    public string SocietyName { get; set; } = "";
    public string? SocietyCode { get; set; }
    public string? City { get; set; }
    public string? TimeZoneId { get; set; }
    public bool IsActive { get; set; }
}

public class SocietyWing
{
    public long WingId { get; set; }
    public int SocietyId { get; set; }
    public string WingName { get; set; } = "";
    public bool IsActive { get; set; }
}

public class Flat
{
    public long FlatId { get; set; }
    public int SocietyId { get; set; }
    public string FlatNumber { get; set; } = "";
    public string? WingBlock { get; set; }
    public long? WingId { get; set; }
    public SocietyWing? Wing { get; set; }
    public bool IsActive { get; set; }
    public bool IsSuspended { get; set; }

    /// <summary>"A-501": wing name (or WingBlock) plus flat number.</summary>
    [NotMapped]
    public string Label
    {
        get
        {
            var wing = Wing?.WingName;
            if (string.IsNullOrWhiteSpace(wing)) wing = WingBlock;
            if (string.IsNullOrWhiteSpace(wing)) return FlatNumber;
            return FlatNumber.StartsWith(wing + "-", StringComparison.OrdinalIgnoreCase) ? FlatNumber : wing + "-" + FlatNumber;
        }
    }
}

public class RoleMaster
{
    public int RoleId { get; set; }
    public string RoleCode { get; set; } = "";
    public string RoleName { get; set; } = "";
    public bool IsActive { get; set; }
}

public class AppUser
{
    public long UserId { get; set; }
    public int SocietyId { get; set; }
    public int RoleId { get; set; }
    public RoleMaster Role { get; set; } = null!;
    public string FullName { get; set; } = "";
    public string UserName { get; set; } = "";
    public string? MobileNumber { get; set; }
    public string? Email { get; set; }
    public string? Password { get; set; }
    public bool IsActive { get; set; }
    public bool IsBlocked { get; set; }
    public string? BlockReason { get; set; }
    public DateTime? BlockedAtUtc { get; set; }
    public long? BlockedByUserId { get; set; }
    public DateTime? LastLoginAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }

    [NotMapped] public string RoleName => Roles.FromCode(Role?.RoleCode);
}

public class FlatResident
{
    public long FlatResidentId { get; set; }
    public long FlatId { get; set; }
    public Flat Flat { get; set; } = null!;
    public long UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public string? RelationshipType { get; set; }
    public bool IsPrimaryOwner { get; set; }
    public bool CanApproveVisitors { get; set; }
    public bool IsActive { get; set; }
    public long? AddedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public record DecisionInfo(string Label, string Verb, string Name, DateTime? AtUtc);

public class VisitorRequest
{
    public long VisitorRequestId { get; set; }
    public int SocietyId { get; set; }
    public long FlatId { get; set; }
    public Flat Flat { get; set; } = null!;
    public string VisitorName { get; set; } = "";
    public string VisitorMobile { get; set; } = "";
    public string? Purpose { get; set; }
    public string? Remarks { get; set; }
    public int StatusId { get; set; }
    public string? RequestSource { get; set; }
    public DateTime SubmittedAtUtc { get; set; }
    public long? CreatedByUserId { get; set; }
    public AppUser? CreatedBy { get; set; }
    public long? PreapprovedByUserId { get; set; }
    public AppUser? Preapprover { get; set; }
    public DateTime? PreapprovalAtUtc { get; set; }
    public DateTime? ValidUntilUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string? PassQrToken { get; set; }

    public List<VisitorDecision> Decisions { get; set; } = new();
    public List<VisitorGateEntry> GateEntries { get; set; } = new();

    /// <summary>Set by AppController.MarkPhotosAsync. The photo bytes are never loaded with the row.</summary>
    [NotMapped] public bool HasPhoto { get; set; }

    [NotMapped] public string Code => "V" + VisitorRequestId.ToString("000000");

    /// <summary>Approved or pre-approved visits whose time has run out show as Expired.</summary>
    [NotMapped]
    public int EffectiveStatus =>
        StatusId is VisitStatus.Accepted or VisitStatus.Preapproved && ValidUntilUtc.HasValue && ValidUntilUtc.Value < DateTime.UtcNow
            ? VisitStatus.Expired : StatusId;

    [NotMapped] public DateTime? InTimeUtc => GateEntries.Select(e => (DateTime?)e.EntryAtUtc).Min();
    [NotMapped] public DateTime? OutTimeUtc => GateEntries.Select(e => e.ExitAtUtc).Max();

    /// <summary>Who approved, rejected or pre-approved this visit. Needs Decisions (with DecisionBy) and Preapprover loaded.</summary>
    public DecisionInfo? GetDecision()
    {
        var d = Decisions.Where(x => x.NewStatusId == VisitStatus.Accepted || x.NewStatusId == VisitStatus.Rejected)
            .OrderByDescending(x => x.DecisionAtUtc).FirstOrDefault();
        if (d != null)
        {
            var rejected = d.NewStatusId == VisitStatus.Rejected;
            return new DecisionInfo(rejected ? "Rejected by" : "Approved by", rejected ? "rejected" : "approved",
                d.DecisionBy?.FullName ?? "Unknown", d.DecisionAtUtc);
        }
        if (PreapprovedByUserId.HasValue)
            return new DecisionInfo("Pre-approved by", "pre-approved", Preapprover?.FullName ?? "Unknown", PreapprovalAtUtc);
        return null;
    }
}

public class VisitorDecision
{
    public long VisitorDecisionId { get; set; }
    public long VisitorRequestId { get; set; }
    public VisitorRequest Request { get; set; } = null!;
    public string Decision { get; set; } = "";
    public long DecisionByUserId { get; set; }
    public AppUser DecisionBy { get; set; } = null!;
    public DateTime DecisionAtUtc { get; set; }
    public int? PreviousStatusId { get; set; }
    public int NewStatusId { get; set; }
    public string RequestSource { get; set; } = "";
}

public class VisitorGateEntry
{
    public long VisitorGateEntryId { get; set; }
    public long VisitorRequestId { get; set; }
    public VisitorRequest Request { get; set; } = null!;
    public long EntryRecordedByUserId { get; set; }
    public long? ExitRecordedByUserId { get; set; }
    public DateTime EntryAtUtc { get; set; }
    public DateTime? ExitAtUtc { get; set; }
}

public class DeliveryEntry
{
    public long DeliveryEntryId { get; set; }
    public int SocietyId { get; set; }
    public long FlatId { get; set; }
    public Flat Flat { get; set; } = null!;
    public string DeliveryPersonName { get; set; } = "";
    public string MobileNumber { get; set; } = "";
    public string CompanyService { get; set; } = "";
    public string? Remarks { get; set; }
    public string DeliveryStatus { get; set; } = "";
    public string ApprovalStatus { get; set; } = "";
    public long EntryRecordedByUserId { get; set; }
    public long? ExitRecordedByUserId { get; set; }
    public DateTime EntryAtUtc { get; set; }
    public DateTime? ExitAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>New table, created by Sql/01_dwaarix_additions.sql.</summary>
public class EmergencyAlert
{
    public long EmergencyAlertId { get; set; }
    public int SocietyId { get; set; }
    public string AlertType { get; set; } = "";
    public string Message { get; set; } = "";
    public long RaisedByUserId { get; set; }
    public AppUser RaisedBy { get; set; } = null!;
    public DateTime RaisedAtUtc { get; set; }
    public bool IsResolved { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public long? ResolvedByUserId { get; set; }
}

public class NotificationType
{
    public int NotificationTypeId { get; set; }
    public string TypeCode { get; set; } = "";
    public string TypeName { get; set; } = "";
    public bool IsActive { get; set; }
}

public class Notification
{
    public long NotificationId { get; set; }
    public long RecipientUserId { get; set; }
    public int NotificationTypeId { get; set; }
    public NotificationType Kind { get; set; } = null!;
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public long? RelatedVisitorRequestId { get; set; }
    public long? RelatedDeliveryEntryId { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ReadAtUtc { get; set; }
    public string DeliveryChannel { get; set; } = "";
}

public class WatchmanWing
{
    public long WatchmanUserId { get; set; }
    public long WingId { get; set; }
}

public class AccountStatusHistory
{
    public long AccountStatusHistoryId { get; set; }
    public long UserId { get; set; }
    public bool? PreviousIsActive { get; set; }
    public bool NewIsActive { get; set; }
    public bool? PreviousIsBlocked { get; set; }
    public bool NewIsBlocked { get; set; }
    public string? Reason { get; set; }
    public long ChangedByUserId { get; set; }
    public DateTime ChangedAtUtc { get; set; }
}

public class AuditLog
{
    public long AuditLogId { get; set; }
    public int? SocietyId { get; set; }
    public long? ActorUserId { get; set; }
    public string ActionCode { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string? EntityId { get; set; }
    public string? Description { get; set; }
    public string? IpAddress { get; set; }
    public string? CorrelationId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
