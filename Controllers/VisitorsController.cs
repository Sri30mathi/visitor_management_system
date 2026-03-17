using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorManagement.API.DTOs;
using VisitorManagement.API.Helpers;
using VisitorManagement.API.Services;

namespace VisitorManagement.API.Controllers;

/// <summary>Visitor entries — CRUD, check-in/out, QR lookup, dashboard, Excel export</summary>
[ApiController]
[Route("api/visitors")]
[Authorize]
[Produces("application/json")]
public class VisitorsController : ControllerBase
{
    private readonly IVisitorService  _svc;
    private readonly IConfiguration   _config;

    public VisitorsController(IVisitorService svc, IConfiguration config)
    {
        _svc    = svc;
        _config = config;
    }

    private string ActorId =>
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";

    /// <summary>Register a new visitor (walk-in or pre-registered).</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<VisitorEntryDto>), 201)]
    [ProducesResponseType(typeof(ApiError), 400)]
    public async Task<IActionResult> Create([FromBody] CreateVisitorEntryRequest req)
    {
        if (!ModelState.IsValid)
            return BadRequest(new ApiError(false, "Validation failed.", Errors()));
        try
        {
            var entry = await _svc.CreateEntryAsync(req, ActorId);
            return CreatedAtAction(nameof(GetById), new { id = entry.EntryId },
                new ApiResponse<VisitorEntryDto>(true, "Visitor registered.", entry));
        }
        catch (KeyNotFoundException ex)      { return BadRequest(new ApiError(false, ex.Message)); }
        catch (InvalidOperationException ex) { return BadRequest(new ApiError(false, ex.Message)); }
    }

    /// <summary>Search and paginate the visitor log with optional filters.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<VisitorEntryDto>>), 200)]
    public async Task<IActionResult> Search(
        [FromQuery] string?   search,
        [FromQuery] string?   status,
        [FromQuery] Guid?     hostId,
        [FromQuery] DateTime? dateFrom,
        [FromQuery] DateTime? dateTo,
        [FromQuery] string    sortBy   = "VisitDateTime",
        [FromQuery] bool      sortDesc = true,
        [FromQuery] int       page     = 1,
        [FromQuery] int       pageSize = 20)
    {
        var filter = new VisitorLogFilter(
            search, status, hostId, dateFrom, dateTo, sortBy, sortDesc, page, pageSize);
        var result = await _svc.SearchAsync(filter);
        return Ok(new ApiResponse<PagedResult<VisitorEntryDto>>(true, "OK", result));
    }

    /// <summary>Get full visitor detail — includes timeline events and IoT scans.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<VisitorEntryDetailDto>), 200)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var entry = await _svc.GetByIdAsync(id);
        return entry is null
            ? NotFound(new ApiError(false, "Visitor entry not found."))
            : Ok(new ApiResponse<VisitorEntryDetailDto>(true, "OK", entry));
    }

    /// <summary>Update a visitor record. Cannot edit checked-out visitors.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<VisitorEntryDto>), 200)]
    [ProducesResponseType(typeof(ApiError), 400)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateVisitorEntryRequest req)
    {
        if (!ModelState.IsValid)
            return BadRequest(new ApiError(false, "Validation failed.", Errors()));
        try
        {
            var entry = await _svc.UpdateAsync(id, req, ActorId);
            return Ok(new ApiResponse<VisitorEntryDto>(true, "Entry updated.", entry));
        }
        catch (KeyNotFoundException ex)      { return NotFound(new ApiError(false, ex.Message)); }
        catch (InvalidOperationException ex) { return BadRequest(new ApiError(false, ex.Message)); }
    }

    /// <summary>Delete a visitor entry. Cannot delete visitors currently checked in. Admin only.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ApiError), 400)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> Delete(Guid id)
    {
        try
        {
            await _svc.DeleteAsync(id);
            return NoContent();
        }
        catch (KeyNotFoundException ex)      { return NotFound(new ApiError(false, ex.Message)); }
        catch (InvalidOperationException ex) { return BadRequest(new ApiError(false, ex.Message)); }
    }

    /// <summary>Quick QR token lookup for IoT gate scanner — lightweight response.</summary>
    [HttpGet("scan/{token}")]
    [ProducesResponseType(typeof(ApiResponse<QrLookupResponse>), 200)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> ScanLookup(string token)
    {
        var result = await _svc.LookupByQrAsync(token);
        return result is null
            ? NotFound(new ApiError(false, $"No visitor found for token '{token}'."))
            : Ok(new ApiResponse<QrLookupResponse>(true, "OK", result));
    }

    /// <summary>
    /// Smart Scan — one call does lookup + auto check-in or check-out.
    /// If visitor is Registered → checks in.
    /// If visitor is CheckedIn  → checks out.
    /// Returns action taken so the UI can react immediately.
    /// </summary>
    [HttpPost("smart-scan")]
    [ProducesResponseType(typeof(ApiResponse<SmartScanResponse>), 200)]
    public async Task<IActionResult> SmartScan([FromBody] SmartScanRequest req)
    {
        try
        {
            var result = await _svc.SmartScanAsync(req, ActorId);
            return Ok(new ApiResponse<SmartScanResponse>(true, result.Message, result));
        }
        catch (Exception ex)
        {
            return BadRequest(new ApiError(false, ex.Message));
        }
    }

    /// <summary>Get full visitor detail by QR token.</summary>
    [HttpGet("by-token/{token}")]
    [ProducesResponseType(typeof(ApiResponse<VisitorEntryDetailDto>), 200)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> GetByToken(string token)
    {
        var entry = await _svc.GetByQrTokenAsync(token);
        return entry is null
            ? NotFound(new ApiError(false, "Token not found."))
            : Ok(new ApiResponse<VisitorEntryDetailDto>(true, "OK", entry));
    }

    /// <summary>Get a base64 PNG QR code image for a visitor badge.</summary>
    [HttpGet("{id:guid}/qrcode")]
    [ProducesResponseType(typeof(ApiResponse<QrCodeResponse>), 200)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> GetQrCode(Guid id)
    {
        try
        {
            var result = await _svc.GetQrCodeAsync(id);
            return Ok(new ApiResponse<QrCodeResponse>(true, "OK", result));
        }
        catch (KeyNotFoundException ex)      { return NotFound(new ApiError(false, ex.Message)); }
        catch (InvalidOperationException ex) { return BadRequest(new ApiError(false, ex.Message)); }
    }

    /// <summary>Check in a registered visitor. Optionally includes IoT scan metadata.</summary>
    [HttpPost("checkin")]
    [ProducesResponseType(typeof(ApiResponse<CheckInOutResponse>), 200)]
    [ProducesResponseType(typeof(ApiError), 400)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> CheckIn([FromBody] CheckInRequest req)
    {
        if (!ModelState.IsValid)
            return BadRequest(new ApiError(false, "Validation failed.", Errors()));
        try
        {
            var result = await _svc.CheckInAsync(req, ActorId);
            return Ok(new ApiResponse<CheckInOutResponse>(true, result.Message, result));
        }
        catch (KeyNotFoundException ex)      { return NotFound(new ApiError(false, ex.Message)); }
        catch (InvalidOperationException ex) { return BadRequest(new ApiError(false, ex.Message)); }
    }

    /// <summary>Check out a visitor currently inside the premises.</summary>
    [HttpPost("checkout")]
    [ProducesResponseType(typeof(ApiResponse<CheckInOutResponse>), 200)]
    [ProducesResponseType(typeof(ApiError), 400)]
    [ProducesResponseType(typeof(ApiError), 404)]
    public async Task<IActionResult> CheckOut([FromBody] CheckOutRequest req)
    {
        if (!ModelState.IsValid)
            return BadRequest(new ApiError(false, "Validation failed.", Errors()));
        try
        {
            var result = await _svc.CheckOutAsync(req, ActorId);
            return Ok(new ApiResponse<CheckInOutResponse>(true, result.Message, result));
        }
        catch (KeyNotFoundException ex)      { return NotFound(new ApiError(false, ex.Message)); }
        catch (InvalidOperationException ex) { return BadRequest(new ApiError(false, ex.Message)); }
    }

    /// <summary>Dashboard statistics — today's counts, hourly trend, top hosts, purpose breakdown.</summary>
    [HttpGet("dashboard")]
    [ProducesResponseType(typeof(ApiResponse<DashboardStatsDto>), 200)]
    public async Task<IActionResult> Dashboard()
    {
        var stats = await _svc.GetDashboardStatsAsync();
        return Ok(new ApiResponse<DashboardStatsDto>(true, "OK", stats));
    }

    /// <summary>Export visitor log to Excel (.xlsx). Accepts same filters as Search.</summary>
    [HttpGet("export")]
    [Produces("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> Export(
        [FromQuery] string?   search,
        [FromQuery] string?   status,
        [FromQuery] Guid?     hostId,
        [FromQuery] DateTime? dateFrom,
        [FromQuery] DateTime? dateTo)
    {
        var filter = new VisitorLogFilter(
            search, status, hostId, dateFrom, dateTo, "VisitDateTime", true, 1, 50000);
        var bytes  = await _svc.ExportToExcelAsync(filter);
        var fname  = $"visitor-log-{DateTime.UtcNow:yyyyMMdd-HHmm}.xlsx";
        return File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fname);
    }

    private Dictionary<string, string[]> Errors() =>
        ModelState.ToDictionary(k => k.Key,
            v => v.Value!.Errors.Select(e => e.ErrorMessage).ToArray());

    /// <summary>Check if a mobile number has an active (Registered/CheckedIn) visit.</summary>
    [HttpGet("check-mobile/{mobile}")]
    [ProducesResponseType(typeof(ApiResponse<ActiveVisitResponse>), 200)]
    public async Task<IActionResult> CheckMobile(string mobile)
    {
        try
        {
            var result = await _svc.CheckMobileAsync(mobile);
            if (result is null)
                return Ok(new ApiResponse<ActiveVisitResponse>(true, "No active visit found.", null));
            return Ok(new ApiResponse<ActiveVisitResponse>(true, "Active visit found.", result));
        }
        catch (Exception ex) { return StatusCode(500, new ApiError(false, ex.Message)); }
    }

    /// <summary>Get full visit history for a mobile number (last 20 visits).</summary>
    [HttpGet("visit-history/{mobile}")]
    [ProducesResponseType(typeof(ApiResponse<List<VisitHistoryItem>>), 200)]
    public async Task<IActionResult> VisitHistory(string mobile)
    {
        try
        {
            var result = await _svc.GetVisitHistoryAsync(mobile);
            return Ok(new ApiResponse<List<VisitHistoryItem>>(true, "OK", result));
        }
        catch (Exception ex) { return StatusCode(500, new ApiError(false, ex.Message)); }
    }

    /// <summary>Generate QR code image encoding the visitor self-registration URL.</summary>
    [HttpGet("registration-qr")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<RegistrationQrDto>), 200)]
    public IActionResult RegistrationQr([FromQuery] string? appUrl = null)
    {
        try
        {
            // Priority: query param → appsettings → auto-detect from request Origin/Referer
            string resolvedUrl;

            if (!string.IsNullOrWhiteSpace(appUrl))
            {
                resolvedUrl = appUrl.TrimEnd('/');
            }
            else if (!string.IsNullOrWhiteSpace(_config["AppUrl"]) &&
                     !_config["AppUrl"]!.Contains("localhost:62356"))
            {
                resolvedUrl = _config["AppUrl"]!.TrimEnd('/');
            }
            else
            {
                // Auto-detect from Referer or Origin header (works when Flutter calls the API)
                var referer = Request.Headers["Referer"].ToString();
                var origin  = Request.Headers["Origin"].ToString();
                var source  = string.IsNullOrEmpty(referer) ? origin : referer;

                if (!string.IsNullOrEmpty(source))
                {
                    var uri = new Uri(source);
                    resolvedUrl = $"{uri.Scheme}://{uri.Host}:{uri.Port}";
                }
                else
                {
                    resolvedUrl = _config["AppUrl"]?.TrimEnd('/') ?? "http://localhost:5000";
                }
            }

            var registrationUrl = $"{resolvedUrl}/#/visitors/new";

            // Use ECCLevel.L for shorter URLs (more reliable encoding)
            var qrBase64 = QrImageHelper.GenerateBase64Png(registrationUrl, 6);

            return Ok(new ApiResponse<RegistrationQrDto>(true, "OK",
                new RegistrationQrDto(registrationUrl, qrBase64)));
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ApiError(false, $"QR generation failed: {ex.Message}"));
        }
    }

}