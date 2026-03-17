using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using VisitorManagement.API.Data;
using VisitorManagement.API.DTOs;
using VisitorManagement.API.Helpers;
using VisitorManagement.API.Models;

namespace VisitorManagement.API.Services;

public interface IVisitorService
{
    Task<VisitorEntryDto>              CreateEntryAsync(CreateVisitorEntryRequest req, string actorId);
    Task<VisitorEntryDetailDto?>       GetByIdAsync(Guid entryId);
    Task<VisitorEntryDetailDto?>       GetByQrTokenAsync(string token);
    Task<QrLookupResponse?>            LookupByQrAsync(string token);
    Task<PagedResult<VisitorEntryDto>> SearchAsync(VisitorLogFilter filter);
    Task<VisitorEntryDto>              UpdateAsync(Guid entryId, UpdateVisitorEntryRequest req, string actorId);
    Task                               DeleteAsync(Guid entryId);
    Task<CheckInOutResponse>           CheckInAsync(CheckInRequest req, string actorId);
    Task<CheckInOutResponse>           CheckOutAsync(CheckOutRequest req, string actorId);
    Task<DashboardStatsDto>            GetDashboardStatsAsync();
    Task<byte[]>                       ExportToExcelAsync(VisitorLogFilter filter);
    Task<QrCodeResponse>               GetQrCodeAsync(Guid entryId);
    Task<SmartScanResponse>            SmartScanAsync(SmartScanRequest req, string actorId);
    Task<ActiveVisitResponse?>         CheckMobileAsync(string mobile);
    Task<List<VisitHistoryItem>>       GetVisitHistoryAsync(string mobile);
}

public class VisitorService : IVisitorService
{
    private readonly AppDbContext             _db;
    private readonly ILogger<VisitorService>  _logger;
    private readonly INotificationService     _notify;

    public VisitorService(
        AppDbContext db,
        ILogger<VisitorService> logger,
        INotificationService notify)
    {
        _db     = db;
        _logger = logger;
        _notify = notify;
    }

    // ── Create ────────────────────────────────────────────────
    public async Task<VisitorEntryDto> CreateEntryAsync(
        CreateVisitorEntryRequest req, string actorId)
    {
        var host = await _db.Hosts.FindAsync(req.HostId)
            ?? throw new KeyNotFoundException("Host not found.");

        if (!host.IsActive)
            throw new InvalidOperationException("Cannot assign an inactive host.");

        // ── Server-side duplicate guard ───────────────────────
        // Prevent re-registration if an active visit already exists for this mobile
        var mobile = req.Mobile.Trim();
        var activeVisit = await _db.VisitorEntries
            .Where(v => v.Mobile == mobile &&
                        (v.Status == VisitorStatus.Registered ||
                         v.Status == VisitorStatus.CheckedIn))
            .FirstOrDefaultAsync();

        if (activeVisit != null)
            throw new InvalidOperationException(
                $"Visitor with mobile {mobile} already has an active visit " +
                $"(Status: {activeVisit.Status}, ID: {activeVisit.EntryId}). " +
                "Please check out the existing visit before registering again.");

        var entry = new VisitorEntry
        {
            VisitorName   = req.VisitorName.Trim(),
            Mobile        = req.Mobile.Trim(),
            Email         = req.Email?.Trim(),
            Company       = req.Company?.Trim(),
            Purpose       = req.Purpose.Trim(),
            HostId        = req.HostId,
            VisitDateTime = req.IsWalkIn ? DateTime.UtcNow : (req.VisitDateTime ?? DateTime.UtcNow),
            Status        = VisitorStatus.Registered,
            QrToken       = QrTokenHelper.Generate(),
            IdType        = req.IdType,
            IdNumber      = req.IdNumber,
            CreatedBy     = actorId,
        };

        _db.VisitorEntries.Add(entry);

        _db.VisitEvents.Add(new VisitEvent
        {
            EntryId     = entry.EntryId,
            EventType   = EventType.Registered,
            EventTime   = DateTime.UtcNow,
            ActorUserId = Guid.TryParse(actorId, out var uid) ? uid : null,
        });

        await _db.SaveChangesAsync();
        entry.Host = host;

        // Send notification — awaited directly so errors surface in logs immediately
        try
        {
            var qr      = QrImageHelper.GenerateBase64Png(entry.QrToken!);
            var payload = new NotificationPayload(
                VisitorName:    entry.VisitorName,
                Mobile:         entry.Mobile,
                Email:          entry.Email,
                Company:        entry.Company,
                Purpose:        entry.Purpose,
                HostName:       host.Name,
                HostDepartment: host.Department,
                QrToken:        entry.QrToken!,
                QrImageBase64:  qr,
                EventTime:      DateTime.UtcNow
            );
            await _notify.SendRegistrationNotificationAsync(payload);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Registration notification failed for {Name}", entry.VisitorName);
        }

        return MappingHelper.ToDto(entry);
    }

    // ── Get by ID ─────────────────────────────────────────────
    public async Task<VisitorEntryDetailDto?> GetByIdAsync(Guid entryId)
    {
        var entry = await _db.VisitorEntries
            .Include(v => v.Host)
            .Include(v => v.VisitEvents.OrderBy(e => e.EventTime))
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.EntryId == entryId);

        return entry is null ? null : MappingHelper.ToDetailDto(entry);
    }

    // ── Get by QR Token ───────────────────────────────────────
    public async Task<VisitorEntryDetailDto?> GetByQrTokenAsync(string token)
    {
        var entry = await _db.VisitorEntries
            .Include(v => v.Host)
            .Include(v => v.VisitEvents.OrderBy(e => e.EventTime))
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.QrToken == token);

        return entry is null ? null : MappingHelper.ToDetailDto(entry);
    }

    // ── QR Quick Lookup (IoT gate scanner) ────────────────────
    public async Task<QrLookupResponse?> LookupByQrAsync(string token)
    {
        var entry = await _db.VisitorEntries
            .Include(v => v.Host)
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.QrToken == token);

        if (entry is null) return null;

        return new QrLookupResponse(
            entry.EntryId, entry.VisitorName, entry.Company,
            entry.Status.ToString(),
            entry.Host?.Name       ?? string.Empty,
            entry.Host?.Department ?? string.Empty,
            entry.Purpose, entry.VisitDateTime,
            CanCheckIn:  entry.Status == VisitorStatus.Registered,
            CanCheckOut: entry.Status == VisitorStatus.CheckedIn);
    }

    // ── Search / Filter ───────────────────────────────────────
    public async Task<PagedResult<VisitorEntryDto>> SearchAsync(VisitorLogFilter f)
    {
        var q = _db.VisitorEntries.Include(v => v.Host).AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var s = f.Search.Trim().ToLower();
            q = q.Where(v =>
                v.VisitorName.ToLower().Contains(s) ||
                v.Mobile.Contains(s) ||
                (v.Company != null && v.Company.ToLower().Contains(s)) ||
                v.Purpose.ToLower().Contains(s) ||
                (v.QrToken != null && v.QrToken.ToLower().Contains(s)) ||
                v.Host!.Name.ToLower().Contains(s));
        }

        if (!string.IsNullOrWhiteSpace(f.Status) &&
            Enum.TryParse<VisitorStatus>(f.Status, true, out var status))
            q = q.Where(v => v.Status == status);

        if (f.HostId.HasValue)   q = q.Where(v => v.HostId == f.HostId.Value);
        if (f.DateFrom.HasValue) q = q.Where(v => v.VisitDateTime >= f.DateFrom.Value);
        if (f.DateTo.HasValue)   q = q.Where(v => v.VisitDateTime < f.DateTo.Value.Date.AddDays(1));

        q = f.SortBy?.ToLower() switch
        {
            "visitorname" => f.SortDesc ? q.OrderByDescending(v => v.VisitorName)   : q.OrderBy(v => v.VisitorName),
            "status"      => f.SortDesc ? q.OrderByDescending(v => v.Status)        : q.OrderBy(v => v.Status),
            "checkintime" => f.SortDesc ? q.OrderByDescending(v => v.CheckInTime)   : q.OrderBy(v => v.CheckInTime),
            _             => f.SortDesc ? q.OrderByDescending(v => v.VisitDateTime) : q.OrderBy(v => v.VisitDateTime),
        };

        var total = await q.CountAsync();
        var items = await q.Skip((f.Page - 1) * f.PageSize).Take(f.PageSize).ToListAsync();

        return new PagedResult<VisitorEntryDto>(
            items.Select(MappingHelper.ToDto).ToList(),
            total, f.Page, f.PageSize,
            (int)Math.Ceiling((double)total / f.PageSize));
    }

    // ── Update ────────────────────────────────────────────────
    public async Task<VisitorEntryDto> UpdateAsync(
        Guid entryId, UpdateVisitorEntryRequest req, string actorId)
    {
        var entry = await _db.VisitorEntries.Include(v => v.Host)
            .FirstOrDefaultAsync(v => v.EntryId == entryId)
            ?? throw new KeyNotFoundException("Visitor entry not found.");

        if (entry.Status == VisitorStatus.CheckedOut)
            throw new InvalidOperationException("Cannot edit a checked-out visitor record.");

        if (req.VisitorName   is not null) entry.VisitorName   = req.VisitorName.Trim();
        if (req.Mobile        is not null) entry.Mobile        = req.Mobile.Trim();
        if (req.Email         is not null) entry.Email         = req.Email.Trim();
        if (req.Company       is not null) entry.Company       = req.Company.Trim();
        if (req.Purpose       is not null) entry.Purpose       = req.Purpose.Trim();
        if (req.VisitDateTime is not null) entry.VisitDateTime = req.VisitDateTime.Value;
        if (req.IdType        is not null) entry.IdType        = req.IdType;
        if (req.IdNumber      is not null) entry.IdNumber      = req.IdNumber;
        if (req.Remarks       is not null) entry.Remarks       = req.Remarks;

        if (req.HostId.HasValue)
        {
            var host = await _db.Hosts.FindAsync(req.HostId.Value)
                ?? throw new KeyNotFoundException("Host not found.");
            entry.HostId = host.HostId;
            entry.Host   = host;
        }

        entry.ModifiedAt = DateTime.UtcNow;
        entry.ModifiedBy = actorId;
        await _db.SaveChangesAsync();
        return MappingHelper.ToDto(entry);
    }

    // ── Delete ────────────────────────────────────────────────
    public async Task DeleteAsync(Guid entryId)
    {
        var entry = await _db.VisitorEntries.FindAsync(entryId)
            ?? throw new KeyNotFoundException("Visitor entry not found.");

        if (entry.Status == VisitorStatus.CheckedIn)
            throw new InvalidOperationException("Cannot delete a visitor currently inside the premises.");

        _db.VisitorEntries.Remove(entry);
        await _db.SaveChangesAsync();
    }

    // ── Check-In ──────────────────────────────────────────────
    public async Task<CheckInOutResponse> CheckInAsync(CheckInRequest req, string actorId)
    {
        var entry = await _db.VisitorEntries.FindAsync(req.EntryId)
            ?? throw new KeyNotFoundException("Visitor entry not found.");

        if (entry.Status != VisitorStatus.Registered)
            throw new InvalidOperationException(
                $"Cannot check in: status is '{entry.Status}'. Only Registered visitors can check in.");

        var now           = DateTime.UtcNow;
        entry.Status      = VisitorStatus.CheckedIn;
        entry.CheckInTime = now;
        entry.ModifiedAt  = now;
        entry.ModifiedBy  = actorId;

        _db.VisitEvents.Add(new VisitEvent
        {
            EntryId     = entry.EntryId,
            EventType   = EventType.CheckIn,
            EventTime   = now,
            ActorUserId = Guid.TryParse(actorId, out var uid) ? uid : null,
            Notes       = req.QrToken is not null ? $"QR: {req.QrToken}" : null,
        });

        await _db.SaveChangesAsync();

        // Send check-in notification — awaited so errors appear in logs immediately
        try
        {
            var host = await _db.Hosts.FindAsync(entry.HostId);
            var qr   = QrImageHelper.GenerateBase64Png(entry.QrToken!);
            var payload = new NotificationPayload(
                VisitorName:    entry.VisitorName,
                Mobile:         entry.Mobile,
                Email:          entry.Email,
                Company:        entry.Company,
                Purpose:        entry.Purpose,
                HostName:       host?.Name       ?? "N/A",
                HostDepartment: host?.Department ?? "N/A",
                QrToken:        entry.QrToken!,
                QrImageBase64:  qr,
                EventTime:      now
            );
            await _notify.SendCheckInNotificationAsync(payload);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check-in notification failed for {Name}", entry.VisitorName);
        }

        return new CheckInOutResponse(entry.EntryId, entry.VisitorName,
            "CheckedIn", now, "Check-in recorded successfully.", null);
    }

    // ── Check-Out ─────────────────────────────────────────────
    public async Task<CheckInOutResponse> CheckOutAsync(CheckOutRequest req, string actorId)
    {
        var entry = await _db.VisitorEntries.FindAsync(req.EntryId)
            ?? throw new KeyNotFoundException("Visitor entry not found.");

        if (entry.Status != VisitorStatus.CheckedIn)
            throw new InvalidOperationException(
                $"Cannot check out: status is '{entry.Status}'. Only CheckedIn visitors can check out.");

        var now             = DateTime.UtcNow;
        entry.Status        = VisitorStatus.CheckedOut;
        entry.CheckOutTime  = now;
        entry.ModifiedAt    = now;
        entry.ModifiedBy    = actorId;
        if (req.Remarks is not null) entry.Remarks = req.Remarks;

        _db.VisitEvents.Add(new VisitEvent
        {
            EntryId     = entry.EntryId,
            EventType   = EventType.CheckOut,
            EventTime   = now,
            ActorUserId = Guid.TryParse(actorId, out var uid2) ? uid2 : null,
            Notes       = req.Remarks,
        });

        await _db.SaveChangesAsync();

        var dur = (int)now.Subtract(entry.CheckInTime!.Value).TotalMinutes;
        return new CheckInOutResponse(entry.EntryId, entry.VisitorName,
            "CheckedOut", now, $"Check-out recorded. Duration: {dur} min.", dur);
    }

    // ── Smart Scan ────────────────────────────────────────────
    /// Single call: looks up by QR token, then auto checks in or out.
    public async Task<SmartScanResponse> SmartScanAsync(SmartScanRequest req, string actorId)
    {
        var entry = await _db.VisitorEntries
            .Include(v => v.Host)
            .FirstOrDefaultAsync(v => v.QrToken == req.QrToken);

        if (entry is null)
            return new SmartScanResponse(
                Guid.Empty, "", null, "", "NotFound",
                $"No visitor found for QR token '{req.QrToken}'.",
                "", "", "", DateTime.UtcNow, null);

        var now = DateTime.UtcNow;

        if (entry.Status == VisitorStatus.Registered)
        {
            // ── Auto Check-In ─────────────────────────────────
            entry.Status      = VisitorStatus.CheckedIn;
            entry.CheckInTime = now;
            entry.ModifiedAt  = now;
            entry.ModifiedBy  = actorId;

            _db.VisitEvents.Add(new VisitEvent
            {
                EntryId     = entry.EntryId,
                EventType   = EventType.CheckIn,
                EventTime   = now,
                ActorUserId = Guid.TryParse(actorId, out var uid1) ? uid1 : null,
                Notes       = $"Smart QR Scan: {req.QrToken}",
            });

            await _db.SaveChangesAsync();
            return new SmartScanResponse(
                entry.EntryId, entry.VisitorName, entry.Company,
                "CheckedIn", "CheckedIn",
                $"{entry.VisitorName} checked in successfully.",
                entry.Host?.Name ?? "", entry.Host?.Department ?? "",
                entry.Purpose, now, null);
        }

        if (entry.Status == VisitorStatus.CheckedIn)
        {
            // ── Auto Check-Out ────────────────────────────────
            entry.Status       = VisitorStatus.CheckedOut;
            entry.CheckOutTime = now;
            entry.ModifiedAt   = now;
            entry.ModifiedBy   = actorId;
            if (req.Remarks is not null) entry.Remarks = req.Remarks;

            _db.VisitEvents.Add(new VisitEvent
            {
                EntryId     = entry.EntryId,
                EventType   = EventType.CheckOut,
                EventTime   = now,
                ActorUserId = Guid.TryParse(actorId, out var uid2) ? uid2 : null,
                Notes       = req.Remarks ?? $"Smart QR Scan: {req.QrToken}",
            });

            await _db.SaveChangesAsync();
            var dur = (int)now.Subtract(entry.CheckInTime!.Value).TotalMinutes;
            return new SmartScanResponse(
                entry.EntryId, entry.VisitorName, entry.Company,
                "CheckedOut", "CheckedOut",
                $"{entry.VisitorName} checked out. Duration: {dur} min.",
                entry.Host?.Name ?? "", entry.Host?.Department ?? "",
                entry.Purpose, now, dur);
        }

        // Already checked out
        return new SmartScanResponse(
            entry.EntryId, entry.VisitorName, entry.Company,
            "CheckedOut", "AlreadyOut",
            $"{entry.VisitorName} has already completed their visit.",
            entry.Host?.Name ?? "", entry.Host?.Department ?? "",
            entry.Purpose, now, null);
    }

    // ── Dashboard Stats ───────────────────────────────────────
    public async Task<DashboardStatsDto> GetDashboardStatsAsync()
    {
        // Use local date so visitors registered at e.g. 11pm local time
        // (which may be next UTC day) still appear on today's dashboard.
        var today       = DateTime.Now.Date;
        var tomorrow    = today.AddDays(1);
        var todayUtc    = today.ToUniversalTime();
        var tomorrowUtc = tomorrow.ToUniversalTime();

        // Month boundaries (local → UTC)
        var monthStart    = new DateTime(today.Year, today.Month, 1);
        var monthStartUtc = monthStart.ToUniversalTime();

        // ── Today's subset (for status counts) ───────────────
        var todayList = await _db.VisitorEntries
            .Where(v => v.VisitDateTime >= todayUtc && v.VisitDateTime < tomorrowUtc)
            .AsNoTracking()
            .ToListAsync();

        // ── All visitors (for charts, top hosts, purposes, counts) ──
        var allVisitors = await _db.VisitorEntries
            .Include(v => v.Host)
            .AsNoTracking()
            .ToListAsync();

        // Hourly distribution — across ALL time
        var hourly = allVisitors
            .GroupBy(v => (v.CheckInTime ?? v.VisitDateTime).ToLocalTime().Hour)
            .Select(g => new HourlyCountDto(g.Key, g.Count()))
            .OrderBy(h => h.Hour)
            .ToList();

        // Top hosts — across ALL time
        var topHosts = allVisitors
            .GroupBy(v => new { v.HostId, Name = v.Host?.Name ?? "", Dept = v.Host?.Department ?? "" })
            .Select(g => new TopHostDto(g.Key.Name, g.Key.Dept, g.Count()))
            .OrderByDescending(h => h.Count)
            .Take(5)
            .ToList();

        // Purpose breakdown — across ALL time
        var purposes = allVisitors
            .GroupBy(v => v.Purpose)
            .Select(g => new PurposeCountDto(g.Key, g.Count()))
            .OrderByDescending(p => p.Count)
            .ToList();

        // This month count
        var totalThisMonth = allVisitors
            .Count(v => v.VisitDateTime >= monthStartUtc);

        return new DashboardStatsDto(
            TotalToday:     todayList.Count,
            Registered:     todayList.Count(v => v.Status == VisitorStatus.Registered),
            CheckedIn:      todayList.Count(v => v.Status == VisitorStatus.CheckedIn),
            CheckedOut:     todayList.Count(v => v.Status == VisitorStatus.CheckedOut),
            TotalThisMonth: totalThisMonth,
            TotalAllTime:   allVisitors.Count,
            HourlyCounts:   hourly,
            TopHosts:       topHosts,
            PurposeCounts:  purposes);
    }

    // ── Export to Excel ───────────────────────────────────────
    public async Task<byte[]> ExportToExcelAsync(VisitorLogFilter filter)
    {
        var result = await SearchAsync(filter with { Page = 1, PageSize = 50000 });

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Visitor Log");

        var headers = new[]
        {
            "Entry ID", "Visitor Name", "Mobile (Masked)", "Company", "Purpose",
            "Host Name", "Department", "Visit Date/Time", "Status",
            "Check-in Time", "Check-out Time", "Duration (min)", "QR Token", "Remarks"
        };

        for (var i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value                      = headers[i];
            cell.Style.Font.Bold            = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1A73E8");
            cell.Style.Font.FontColor       = XLColor.White;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        for (var r = 0; r < result.Items.Count; r++)
        {
            var v   = result.Items[r];
            var row = r + 2;
            if (r % 2 == 1)
                ws.Row(row).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8F9FA");

            ws.Cell(row, 1).Value  = v.EntryId.ToString();
            ws.Cell(row, 2).Value  = v.VisitorName;
            ws.Cell(row, 3).Value  = v.MobileMasked;
            ws.Cell(row, 4).Value  = v.Company    ?? "";
            ws.Cell(row, 5).Value  = v.Purpose;
            ws.Cell(row, 6).Value  = v.HostName;
            ws.Cell(row, 7).Value  = v.HostDepartment;
            ws.Cell(row, 8).Value  = v.VisitDateTime.ToString("dd-MMM-yyyy HH:mm");
            ws.Cell(row, 9).Value  = v.Status;
            ws.Cell(row, 10).Value = v.CheckInTime?.ToString("dd-MMM-yyyy HH:mm")  ?? "";
            ws.Cell(row, 11).Value = v.CheckOutTime?.ToString("dd-MMM-yyyy HH:mm") ?? "";
            ws.Cell(row, 12).Value = v.DurationMinutes?.ToString() ?? "";
            ws.Cell(row, 13).Value = v.QrToken  ?? "";
            ws.Cell(row, 14).Value = v.Remarks  ?? "";
        }

        ws.Columns().AdjustToContents();
        ws.SheetView.Freeze(1, 0);

        var sum = wb.Worksheets.Add("Summary");
        sum.Cell(1, 1).Value = "Export Summary"; sum.Cell(1, 1).Style.Font.Bold = true;
        sum.Cell(2, 1).Value = "Generated At";   sum.Cell(2, 2).Value = DateTime.UtcNow.ToString("dd-MMM-yyyy HH:mm UTC");
        sum.Cell(3, 1).Value = "Total Records";  sum.Cell(3, 2).Value = result.TotalCount;
        sum.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ── QR Code Image ─────────────────────────────────────────
    public async Task<QrCodeResponse> GetQrCodeAsync(Guid entryId)
    {
        var entry = await _db.VisitorEntries.AsNoTracking()
            .FirstOrDefaultAsync(v => v.EntryId == entryId)
            ?? throw new KeyNotFoundException("Visitor entry not found.");

        if (entry.QrToken is null)
            throw new InvalidOperationException("No QR token assigned to this entry.");

        return new QrCodeResponse(
            entry.EntryId.ToString(),
            entry.QrToken,
            QrImageHelper.GenerateBase64Png(entry.QrToken));
    }

    // ── Check mobile — active visit ───────────────────────────
    public async Task<ActiveVisitResponse?> CheckMobileAsync(string mobile)
    {
        var normalised = mobile.Trim();

        // Find any active (Registered or CheckedIn) visit for this mobile
        var entry = await _db.VisitorEntries
            .Include(v => v.Host)
            .Where(v => v.Mobile == normalised &&
                        (v.Status == VisitorStatus.Registered ||
                         v.Status == VisitorStatus.CheckedIn))
            .OrderByDescending(v => v.VisitDateTime)
            .FirstOrDefaultAsync();

        if (entry is null) return null;

        var totalVisits = await _db.VisitorEntries
            .CountAsync(v => v.Mobile == normalised);

        return new ActiveVisitResponse(
            EntryId:        entry.EntryId,
            VisitorName:    entry.VisitorName,
            Mobile:         entry.Mobile,
            Company:        entry.Company,
            Purpose:        entry.Purpose,
            HostName:       entry.Host?.Name       ?? "N/A",
            HostDepartment: entry.Host?.Department ?? "N/A",
            Status:         entry.Status.ToString(),
            VisitDateTime:  entry.VisitDateTime,
            CheckInTime:    entry.CheckInTime,
            QrToken:        entry.QrToken,
            TotalVisits:    totalVisits
        );
    }

    // ── Visit history for a mobile number ─────────────────────
    public async Task<List<VisitHistoryItem>> GetVisitHistoryAsync(string mobile)
    {
        var entries = await _db.VisitorEntries
            .Include(v => v.Host)
            .Where(v => v.Mobile == mobile.Trim())
            .OrderByDescending(v => v.VisitDateTime)
            .Take(20)
            .ToListAsync();

        return entries.Select(e =>
        {
            int? dur = (e.CheckInTime.HasValue && e.CheckOutTime.HasValue)
                ? (int)(e.CheckOutTime.Value - e.CheckInTime.Value).TotalMinutes
                : null;
            return new VisitHistoryItem(
                EntryId:         e.EntryId,
                Purpose:         e.Purpose,
                HostName:        e.Host?.Name       ?? "N/A",
                HostDepartment:  e.Host?.Department ?? "N/A",
                Status:          e.Status.ToString(),
                VisitDateTime:   e.VisitDateTime,
                CheckInTime:     e.CheckInTime,
                CheckOutTime:    e.CheckOutTime,
                DurationMinutes: dur
            );
        }).ToList();
    }

}