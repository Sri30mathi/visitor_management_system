using Microsoft.EntityFrameworkCore;
using VisitorManagement.API.Data;
using VisitorManagement.API.DTOs;
using VisitorManagement.API.Models;

namespace VisitorManagement.API.Services;

public interface IAuthService
{
    Task<LoginResponse>  LoginAsync(LoginRequest req);
    Task<UserProfileDto> RegisterAsync(RegisterUserRequest req);
    Task                 ChangePasswordAsync(Guid userId, ChangePasswordRequest req);
    Task<UserProfileDto> GetProfileAsync(Guid userId);
}

public class AuthService : IAuthService
{
    private readonly AppDbContext   _db;
    private readonly IJwtService    _jwt;
    private readonly IConfiguration _config;

    public AuthService(AppDbContext db, IJwtService jwt, IConfiguration config)
    {
        _db     = db;
        _jwt    = jwt;
        _config = config;
    }

    // ── Login ─────────────────────────────────────────────────
    public async Task<LoginResponse> LoginAsync(LoginRequest req)
    {
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == req.Email.Trim().ToLower() && u.IsActive)
            ?? throw new UnauthorizedAccessException("Invalid email or password.");

        if (!BCrypt.Net.BCrypt.Verify(req.Password, user.PasswordHash))
            throw new UnauthorizedAccessException("Invalid email or password.");

        user.LastLoginAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var accessToken = _jwt.GenerateAccessToken(user);
        var expires     = DateTime.UtcNow.AddHours(_config.GetValue<int>("Jwt:ExpiresHours", 12));

        // No refresh token — simplified auth, access token only
        return new LoginResponse(accessToken,
            user.UserId.ToString(), user.FullName, user.Role, expires);
    }

    // ── Register ──────────────────────────────────────────────
    public async Task<UserProfileDto> RegisterAsync(RegisterUserRequest req)
    {
        var email  = req.Email.Trim().ToLower();
        var exists = await _db.Users.AnyAsync(u => u.Email == email);
        if (exists) throw new InvalidOperationException("Email already registered.");

        var user = new AppUser
        {
            FullName     = req.FullName.Trim(),
            Email        = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password),
            Role         = req.Role,
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        return new UserProfileDto(user.UserId.ToString(), user.FullName, user.Email, user.Role, user.CreatedAt);
    }

    // ── Change Password ───────────────────────────────────────
    public async Task ChangePasswordAsync(Guid userId, ChangePasswordRequest req)
    {
        var user = await _db.Users.FindAsync(userId)
            ?? throw new KeyNotFoundException("User not found.");

        if (!BCrypt.Net.BCrypt.Verify(req.CurrentPassword, user.PasswordHash))
            throw new UnauthorizedAccessException("Current password is incorrect.");

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        await _db.SaveChangesAsync();
    }

    // ── Profile ───────────────────────────────────────────────
    public async Task<UserProfileDto> GetProfileAsync(Guid userId)
    {
        var user = await _db.Users.FindAsync(userId)
            ?? throw new KeyNotFoundException("User not found.");
        return new UserProfileDto(user.UserId.ToString(), user.FullName, user.Email, user.Role, user.CreatedAt);
    }
}