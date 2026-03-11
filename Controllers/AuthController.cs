using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorManagement.API.DTOs;
using VisitorManagement.API.Services;

namespace VisitorManagement.API.Controllers;

/// <summary>Authentication — login, register, profile, change password</summary>
[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _svc;
    public AuthController(IAuthService svc) => _svc = svc;

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>Login with email and password. Returns JWT access token.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), 200)]
    [ProducesResponseType(typeof(ApiError), 401)]
    public async Task<IActionResult> Login([FromBody] LoginRequest req)
    {
        if (!ModelState.IsValid)
            return BadRequest(new ApiError(false, "Validation failed.", Errors()));
        try
        {
            var result = await _svc.LoginAsync(req);
            return Ok(new ApiResponse<LoginResponse>(true, "Login successful.", result));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new ApiError(false, ex.Message));
        }
    }

    /// <summary>Get current user profile.</summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<UserProfileDto>), 200)]
    public async Task<IActionResult> Me()
    {
        var profile = await _svc.GetProfileAsync(UserId);
        return Ok(new ApiResponse<UserProfileDto>(true, "OK", profile));
    }

    /// <summary>Register a new user. Admin only.</summary>
    [HttpPost("register")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(ApiResponse<UserProfileDto>), 201)]
    [ProducesResponseType(typeof(ApiError), 400)]
    public async Task<IActionResult> Register([FromBody] RegisterUserRequest req)
    {
        if (!ModelState.IsValid)
            return BadRequest(new ApiError(false, "Validation failed.", Errors()));
        try
        {
            var user = await _svc.RegisterAsync(req);
            return StatusCode(201, new ApiResponse<UserProfileDto>(true, "User created.", user));
        }
        catch (InvalidOperationException ex) { return Conflict(new ApiError(false, ex.Message)); }
    }

    /// <summary>Change password for the currently logged-in user.</summary>
    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ApiError), 400)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest req)
    {
        if (!ModelState.IsValid)
            return BadRequest(new ApiError(false, "Validation failed.", Errors()));
        try
        {
            await _svc.ChangePasswordAsync(UserId, req);
            return NoContent();
        }
        catch (UnauthorizedAccessException ex) { return BadRequest(new ApiError(false, ex.Message)); }
    }

    private Dictionary<string, string[]> Errors() =>
        ModelState.ToDictionary(k => k.Key,
            v => v.Value!.Errors.Select(e => e.ErrorMessage).ToArray());
}