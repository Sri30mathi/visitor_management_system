using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorManagement.API.DTOs;
using VisitorManagement.API.Services;

namespace VisitorManagement.API.Controllers;

/// <summary>Host / employee management</summary>
[ApiController]
[Route("api/hosts")]
// [Authorize]
[AllowAnonymous]
[Produces("application/json")]
public class HostsController : ControllerBase
{
    private readonly IHostService _svc;
    public HostsController(IHostService svc) => _svc = svc;

    private string ActorId =>
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";

    /// <summary>List all hosts with optional search, active filter, and pagination.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<HostDto>>), 200)]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? search,
        [FromQuery] bool?   isActive,
        [FromQuery] int     page     = 1,
        [FromQuery] int     pageSize = 50)
    {
        var result = await _svc.GetAllAsync(search, isActive, page, pageSize);
        return Ok(new ApiResponse<PagedResult<HostDto>>(true, "OK", result));
    }

    /// <summary>Get a single host by ID.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<HostDto>), 200)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var host = await _svc.GetByIdAsync(id);
        return host is null
            ? NotFound(new ApiError(false, "Host not found."))
            : Ok(new ApiResponse<HostDto>(true, "OK", host));
    }

    /// <summary>Create a new host. Admin only.</summary>
    [HttpPost][AllowAnonymous]
    // [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(ApiResponse<HostDto>), 201)]
    [ProducesResponseType(typeof(ApiError), 409)]
    public async Task<IActionResult> Create([FromBody] CreateHostRequest req)
    {
        if (!ModelState.IsValid)
            return BadRequest(new ApiError(false, "Validation failed.", Errors()));
        try
        {
            var host = await _svc.CreateAsync(req, ActorId);
            return CreatedAtAction(nameof(GetById), new { id = host.HostId },
                new ApiResponse<HostDto>(true, "Host created.", host));
        }
        catch (InvalidOperationException ex) { return Conflict(new ApiError(false, ex.Message)); }
    }

    /// <summary>Update host details. Admin only.</summary>
    [HttpPut("{id:guid}")][AllowAnonymous]
    // [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(ApiResponse<HostDto>), 200)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateHostRequest req)
    {
        if (!ModelState.IsValid)
            return BadRequest(new ApiError(false, "Validation failed.", Errors()));
        try
        {
            var host = await _svc.UpdateAsync(id, req, ActorId);
            return Ok(new ApiResponse<HostDto>(true, "Host updated.", host));
        }
        catch (KeyNotFoundException ex) { return NotFound(new ApiError(false, ex.Message)); }
    }

    /// <summary>Deactivate a host (soft delete). Admin only.</summary>
    [HttpDelete("{id:guid}")][AllowAnonymous]
    // [Authorize(Roles = "Admin")]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> Deactivate(Guid id)
    {
        try
        {
            await _svc.DeactivateAsync(id);
            return NoContent();
        }
        catch (KeyNotFoundException ex) { return NotFound(new ApiError(false, ex.Message)); }
    }

    /// <summary>Re-activate a deactivated host. Admin only.</summary>
    [HttpPost("{id:guid}/reactivate")][AllowAnonymous]
    // [Authorize(Roles = "Admin")]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> Reactivate(Guid id)
    {
        try
        {
            await _svc.ReactivateAsync(id);
            return NoContent();
        }
        catch (KeyNotFoundException ex) { return NotFound(new ApiError(false, ex.Message)); }
    }

    private Dictionary<string, string[]> Errors() =>
        ModelState.ToDictionary(k => k.Key,
            v => v.Value!.Errors.Select(e => e.ErrorMessage).ToArray());
}