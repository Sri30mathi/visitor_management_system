using Microsoft.EntityFrameworkCore;
using VisitorManagement.API.Models;
using Host = VisitorManagement.API.Models.Host; 

namespace VisitorManagement.API.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<AppUser>      Users          { get; set; }
    public DbSet<Host>         Hosts          { get; set; }
    public DbSet<VisitorEntry> VisitorEntries { get; set; }
    public DbSet<VisitEvent>   VisitEvents    { get; set; }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        // ── AppUser ──────────────────────────────────────────
        b.Entity<AppUser>(e =>
        {
            e.ToTable("AppUsers");
            e.HasKey(u => u.UserId);
            e.Property(u => u.UserId).HasDefaultValueSql("NEWSEQUENTIALID()");
            e.Property(u => u.FullName).HasMaxLength(100).IsRequired();
            e.Property(u => u.Email).HasMaxLength(150).IsRequired();
            e.Property(u => u.PasswordHash).HasMaxLength(500).IsRequired();
            e.Property(u => u.Role).HasMaxLength(50).HasDefaultValue("Security");
            e.Property(u => u.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            e.HasIndex(u => u.Email).IsUnique().HasDatabaseName("UX_AppUsers_Email");
        });

        // ── Host ─────────────────────────────────────────────
        b.Entity<Host>(e =>
        {
            e.ToTable("Hosts");
            e.HasKey(h => h.HostId);
            e.Property(h => h.HostId).HasDefaultValueSql("NEWSEQUENTIALID()");
            e.Property(h => h.Name).HasMaxLength(100).IsRequired();
            e.Property(h => h.Email).HasMaxLength(150).IsRequired();
            e.Property(h => h.Phone).HasMaxLength(20);
            e.Property(h => h.Department).HasMaxLength(100).IsRequired();
            e.Property(h => h.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            e.HasIndex(h => h.Email).IsUnique().HasDatabaseName("UX_Hosts_Email");
        });

        // ── VisitorEntry ─────────────────────────────────────
        b.Entity<VisitorEntry>(e =>
        {
            e.ToTable("VisitorEntries");
            e.HasKey(v => v.EntryId);
            e.Property(v => v.EntryId).HasDefaultValueSql("NEWSEQUENTIALID()");
            e.Property(v => v.VisitorName).HasMaxLength(100).IsRequired();
            e.Property(v => v.Mobile).HasMaxLength(20).IsRequired();
            e.Property(v => v.Email).HasMaxLength(150);
            e.Property(v => v.Company).HasMaxLength(150);
            e.Property(v => v.Purpose).HasMaxLength(200).IsRequired();
            e.Property(v => v.QrToken).HasMaxLength(100);
            e.Property(v => v.IdType).HasMaxLength(50);
            e.Property(v => v.IdNumber).HasMaxLength(100);
            e.Property(v => v.PhotoUrl).HasMaxLength(500);
            e.Property(v => v.Remarks).HasMaxLength(500);
            e.Property(v => v.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(v => v.Status)
             .HasConversion<string>()
             .HasDefaultValue(VisitorStatus.Registered)
             .HasMaxLength(20);
            e.HasIndex(v => v.QrToken)
             .IsUnique()
             .HasFilter("[QrToken] IS NOT NULL")
             .HasDatabaseName("UX_VisitorEntries_QrToken");
            e.HasIndex(v => v.Mobile).HasDatabaseName("IX_VisitorEntries_Mobile");
            e.HasIndex(v => v.Status).HasDatabaseName("IX_VisitorEntries_Status");
            e.HasIndex(v => v.VisitDateTime).HasDatabaseName("IX_VisitorEntries_VisitDateTime");
            e.HasIndex(v => new { v.HostId, v.Status }).HasDatabaseName("IX_VisitorEntries_HostId_Status");
            e.HasOne(v => v.Host).WithMany(h => h.VisitorEntries)
             .HasForeignKey(v => v.HostId).OnDelete(DeleteBehavior.Restrict);
        });

        // ── VisitEvent ───────────────────────────────────────
        b.Entity<VisitEvent>(e =>
        {
            e.ToTable("VisitEvents");
            e.HasKey(ev => ev.EventId);
            e.Property(ev => ev.EventId).HasDefaultValueSql("NEWSEQUENTIALID()");
            e.Property(ev => ev.EventType).HasConversion<string>().HasMaxLength(20);
            e.Property(ev => ev.Notes).HasMaxLength(500);
            e.Property(ev => ev.EventTime).HasDefaultValueSql("SYSUTCDATETIME()");
            e.HasIndex(ev => ev.EntryId).HasDatabaseName("IX_VisitEvents_EntryId");
            e.HasOne(ev => ev.Entry).WithMany(v => v.VisitEvents)
             .HasForeignKey(ev => ev.EntryId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}