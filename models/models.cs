using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace VisitorManagement.API.Models;

// ─────────────────────────────────────────────────────────
//  Enums
// ─────────────────────────────────────────────────────────
public enum VisitorStatus { Registered, CheckedIn, CheckedOut }
public enum EventType     { Registered, CheckIn, CheckOut }

// ─────────────────────────────────────────────────────────
//  Audit base
// ─────────────────────────────────────────────────────────
public abstract class AuditableEntity
{
    public DateTime  CreatedAt  { get; set; } = DateTime.UtcNow;
    public string?   CreatedBy  { get; set; }
    public DateTime? ModifiedAt { get; set; }
    public string?   ModifiedBy { get; set; }
}

// ─────────────────────────────────────────────────────────
//  AppUser
// ─────────────────────────────────────────────────────────
public class AppUser
{
    [Key]
    public Guid   UserId       { get; set; } = Guid.NewGuid();
    [Required, MaxLength(100)]
    public string FullName     { get; set; } = string.Empty;
    [Required, MaxLength(150)]
    public string Email        { get; set; } = string.Empty;
    [Required]
    public string PasswordHash { get; set; } = string.Empty;
    [MaxLength(50)]
    public string    Role         { get; set; } = "Security";
    public bool      IsActive     { get; set; } = true;
    public DateTime  CreatedAt    { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt  { get; set; }
}

// ─────────────────────────────────────────────────────────
//  Host
// ─────────────────────────────────────────────────────────
public class Host : AuditableEntity
{
    [Key]
    public Guid   HostId     { get; set; } = Guid.NewGuid();
    [Required, MaxLength(100)]
    public string Name       { get; set; } = string.Empty;
    [Required, MaxLength(150)]
    public string Email      { get; set; } = string.Empty;
    [MaxLength(20)]
    public string? Phone     { get; set; }
    [MaxLength(100)]
    public string Department { get; set; } = string.Empty;
    public bool IsActive     { get; set; } = true;

    public ICollection<VisitorEntry> VisitorEntries { get; set; } = new List<VisitorEntry>();
}

// ─────────────────────────────────────────────────────────
//  VisitorEntry
// ─────────────────────────────────────────────────────────
public class VisitorEntry : AuditableEntity
{
    [Key]
    public Guid EntryId { get; set; } = Guid.NewGuid();

    [Required, MaxLength(100)]
    public string  VisitorName { get; set; } = string.Empty;
    [Required, MaxLength(20)]
    public string  Mobile      { get; set; } = string.Empty;
    [MaxLength(150)]
    public string? Email       { get; set; }
    [MaxLength(150)]
    public string? Company     { get; set; }
    [Required, MaxLength(200)]
    public string Purpose { get; set; } = string.Empty;
    [Required]
    public Guid HostId    { get; set; }

    public DateTime      VisitDateTime { get; set; }
    public VisitorStatus Status        { get; set; } = VisitorStatus.Registered;

    [MaxLength(100)]
    public string? QrToken  { get; set; }
    [MaxLength(50)]
    public string? IdType   { get; set; }
    [MaxLength(100)]
    public string? IdNumber { get; set; }
    [MaxLength(500)]
    public string? PhotoUrl { get; set; }

    public DateTime? CheckInTime  { get; set; }
    public DateTime? CheckOutTime { get; set; }
    [MaxLength(500)]
    public string?   Remarks      { get; set; }

    [ForeignKey(nameof(HostId))]
    public Host? Host { get; set; }

    public ICollection<VisitEvent> VisitEvents { get; set; } = new List<VisitEvent>();
}

// ─────────────────────────────────────────────────────────
//  VisitEvent (immutable audit trail)
// ─────────────────────────────────────────────────────────
public class VisitEvent
{
    [Key]
    public Guid      EventId     { get; set; } = Guid.NewGuid();
    [Required]
    public Guid      EntryId     { get; set; }
    public EventType EventType   { get; set; }
    public DateTime  EventTime   { get; set; } = DateTime.UtcNow;
    public Guid?     ActorUserId { get; set; }
    [MaxLength(500)]
    public string?   Notes       { get; set; }

    [ForeignKey(nameof(EntryId))]
    public VisitorEntry? Entry { get; set; }
}