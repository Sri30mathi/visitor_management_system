using VisitorManagement.API.Models;

namespace VisitorManagement.API.Data;

/// <summary>
/// Runs on every API startup — safe to call multiple times.
/// Fixes BCrypt password hashes (SQL script inserts 'NEEDS_HASH' placeholder).
/// Hosts table is intentionally left empty — add hosts via Swagger.
/// </summary>
public static class DatabaseSeeder
{
    private static readonly Guid AdminId    = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SecurityId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static async Task SeedAsync(AppDbContext db, ILogger logger)
    {
        bool changed = false;

        // ── Admin ──────────────────────────────────────────────
        var admin = await db.Users.FindAsync(AdminId);
        if (admin == null)
        {
            db.Users.Add(new AppUser
            {
                UserId       = AdminId,
                FullName     = "Admin User",
                Email        = "admin@corp.com",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"),
                Role         = "Admin",
                IsActive     = true,
                CreatedAt    = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            });
            logger.LogInformation("Seeded: admin@corp.com");
            changed = true;
        }
        else if (!admin.PasswordHash.StartsWith("$2"))
        {
            admin.PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123");
            logger.LogInformation("Password hash fixed: admin@corp.com");
            changed = true;
        }

        // ── Security ───────────────────────────────────────────
        var security = await db.Users.FindAsync(SecurityId);
        if (security == null)
        {
            db.Users.Add(new AppUser
            {
                UserId       = SecurityId,
                FullName     = "Security Guard",
                Email        = "security@corp.com",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Security@123"),
                Role         = "Security",
                IsActive     = true,
                CreatedAt    = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            });
            logger.LogInformation("Seeded: security@corp.com");
            changed = true;
        }
        else if (!security.PasswordHash.StartsWith("$2"))
        {
            security.PasswordHash = BCrypt.Net.BCrypt.HashPassword("Security@123");
            logger.LogInformation("Password hash fixed: security@corp.com");
            changed = true;
        }

        if (changed) await db.SaveChangesAsync();

        // Hosts table is intentionally empty.
        // Add hosts via: POST /api/hosts (Admin token required)
    }
}