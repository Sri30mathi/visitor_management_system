using System.ComponentModel.DataAnnotations;

namespace VisitorManagement.API.DTOs;

// ─────────────────────────────────────────────────────────
//  Auth
// ─────────────────────────────────────────────────────────
public record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required]               string Password
);

public record LoginResponse(
    string   AccessToken,
    string   UserId,
    string   FullName,
    string   Role,
    DateTime ExpiresAt
);

public record RegisterUserRequest(
    [Required, MaxLength(100)] string FullName,
    [Required, EmailAddress]   string Email,
    [Required, MinLength(8)]   string Password,
    string Role = "Security"
);

public record ChangePasswordRequest(
    [Required]               string CurrentPassword,
    [Required, MinLength(8)] string NewPassword
);

public record UserProfileDto(
    string   UserId,
    string   FullName,
    string   Email,
    string   Role,
    DateTime CreatedAt
);

// ─────────────────────────────────────────────────────────
//  Host
// ─────────────────────────────────────────────────────────
public record HostDto(
    Guid    HostId,
    string  Name,
    string  Email,
    string? Phone,
    string  Department,
    bool    IsActive,
    int     TotalVisitors
);

public record CreateHostRequest(
    [Required, MaxLength(100)] string  Name,
    [Required, EmailAddress]   string  Email,
    [MaxLength(20)]            string? Phone,
    [Required, MaxLength(100)] string  Department
);

public record UpdateHostRequest(
    [MaxLength(100)] string? Name,
    [EmailAddress]   string? Email,
    [MaxLength(20)]  string? Phone,
    [MaxLength(100)] string? Department,
    bool? IsActive
);

// ─────────────────────────────────────────────────────────
//  Visitor Entry — Requests
// ─────────────────────────────────────────────────────────
public record CreateVisitorEntryRequest(
    [Required, MaxLength(100)]     string   VisitorName,
    [Required, MaxLength(20)]      string   Mobile,
    [EmailAddress, MaxLength(150)] string?  Email,
    [MaxLength(150)]               string?  Company,
    [Required, MaxLength(200)]     string   Purpose,
    [Required]                     Guid     HostId,
    DateTime?                               VisitDateTime,
    [MaxLength(50)]                string?  IdType,
    [MaxLength(100)]               string?  IdNumber,
    bool                                    IsWalkIn = true
);

public record UpdateVisitorEntryRequest(
    [MaxLength(100)] string?   VisitorName,
    [MaxLength(20)]  string?   Mobile,
    [EmailAddress]   string?   Email,
    [MaxLength(150)] string?   Company,
    [MaxLength(200)] string?   Purpose,
    Guid?                      HostId,
    DateTime?                  VisitDateTime,
    [MaxLength(50)]  string?   IdType,
    [MaxLength(100)] string?   IdNumber,
    [MaxLength(500)] string?   Remarks
);

// ─────────────────────────────────────────────────────────
//  Visitor Entry — Responses
// ─────────────────────────────────────────────────────────
public record VisitorEntryDto(
    Guid      EntryId,
    string    VisitorName,
    string    MobileMasked,
    string?   EmailMasked,
    string?   Company,
    string    Purpose,
    Guid      HostId,
    string    HostName,
    string    HostDepartment,
    DateTime  VisitDateTime,
    string    Status,
    string?   QrToken,
    string?   IdType,
    string?   IdNumber,
    DateTime? CheckInTime,
    DateTime? CheckOutTime,
    string?   Remarks,
    string?   PhotoUrl,
    DateTime  CreatedAt,
    int?      DurationMinutes
);

public record VisitorEntryDetailDto(
    Guid      EntryId,
    string    VisitorName,
    string    Mobile,
    string?   Email,
    string?   Company,
    string    Purpose,
    Guid      HostId,
    string    HostName,
    string    HostDepartment,
    string?   HostPhone,
    string?   HostEmail,
    DateTime  VisitDateTime,
    string    Status,
    string?   QrToken,
    string?   IdType,
    string?   IdNumber,
    DateTime? CheckInTime,
    DateTime? CheckOutTime,
    string?   Remarks,
    string?   PhotoUrl,
    DateTime  CreatedAt,
    int?      DurationMinutes,
    List<VisitEventDto> Events
);

// ─────────────────────────────────────────────────────────
//  Check-in / Check-out
// ─────────────────────────────────────────────────────────
// ─────────────────────────────────────────────────────────
//  Smart Scan — single API: lookup + auto check-in/out
// ─────────────────────────────────────────────────────────
public record SmartScanRequest(
    string  QrToken,
    string? Remarks,    // used if action is check-out
    string? DeviceInfo
);

public record SmartScanResponse(
    Guid     EntryId,
    string   VisitorName,
    string?  Company,
    string   Status,       // resulting status after action
    string   Action,       // "CheckedIn" | "CheckedOut" | "AlreadyOut" | "NotFound"
    string   Message,
    string   HostName,
    string   HostDepartment,
    string   Purpose,
    DateTime EventTime,
    int?     DurationMinutes
);

public record CheckInRequest(
    [Required] Guid   EntryId,
    string?           QrToken,
    string?           DeviceInfo
);

public record CheckOutRequest(
    [Required] Guid   EntryId,
    [MaxLength(500)]
    string?           Remarks,
    string?           DeviceInfo
);

public record CheckInOutResponse(
    Guid      EntryId,
    string    VisitorName,
    string    Status,
    DateTime  EventTime,
    string    Message,
    int?      DurationMinutes
);

// ─────────────────────────────────────────────────────────
//  QR Lookup
// ─────────────────────────────────────────────────────────
public record QrLookupResponse(
    Guid     EntryId,
    string   VisitorName,
    string?  Company,
    string   Status,
    string   HostName,
    string   HostDepartment,
    string   Purpose,
    DateTime VisitDateTime,
    bool     CanCheckIn,
    bool     CanCheckOut
);

// ─────────────────────────────────────────────────────────
//  Visit Events
// ─────────────────────────────────────────────────────────
public record VisitEventDto(
    Guid     EventId,
    string   EventType,
    DateTime EventTime,
    string?  Notes
);

// ─────────────────────────────────────────────────────────
//  Visitor Log Filter + Pagination
// ─────────────────────────────────────────────────────────
public record VisitorLogFilter(
    string?   Search,
    string?   Status,
    Guid?     HostId,
    DateTime? DateFrom,
    DateTime? DateTo,
    string    SortBy   = "VisitDateTime",
    bool      SortDesc = true,
    int       Page     = 1,
    int       PageSize = 20
);

public record PagedResult<T>(
    List<T> Items,
    int     TotalCount,
    int     Page,
    int     PageSize,
    int     TotalPages
);

// ─────────────────────────────────────────────────────────
//  Dashboard
// ─────────────────────────────────────────────────────────
public record DashboardStatsDto(
    int  TotalToday,
    int  Registered,
    int  CheckedIn,
    int  CheckedOut,
    int  TotalThisMonth,
    int  TotalAllTime,
    List<HourlyCountDto>  HourlyCounts,
    List<TopHostDto>      TopHosts,
    List<PurposeCountDto> PurposeCounts
);

public record HourlyCountDto  (int Hour,       int Count);
public record TopHostDto      (string HostName, string Department, int Count);
public record PurposeCountDto (string Purpose,  int Count);

// ─────────────────────────────────────────────────────────
//  QR Code Image
// ─────────────────────────────────────────────────────────
public record QrCodeResponse(
    string EntryId,
    string QrToken,
    string QrImageBase64
);

// ─────────────────────────────────────────────────────────
//  Common response envelopes
// ─────────────────────────────────────────────────────────

// ─────────────────────────────────────────────────────────────
//  Mobile check — active visit & visit history
// ─────────────────────────────────────────────────────────────
public record ActiveVisitResponse(
    Guid     EntryId,
    string   VisitorName,
    string   Mobile,
    string?  Company,
    string   Purpose,
    string   HostName,
    string   HostDepartment,
    string   Status,
    DateTime VisitDateTime,
    DateTime? CheckInTime,
    string?  QrToken,
    int      TotalVisits        // how many times this mobile has visited
);

public record VisitHistoryItem(
    Guid      EntryId,
    string    Purpose,
    string    HostName,
    string    HostDepartment,
    string    Status,
    DateTime  VisitDateTime,
    DateTime? CheckInTime,
    DateTime? CheckOutTime,
    int?      DurationMinutes
);


// ─────────────────────────────────────────────────────────────
//  Registration QR
// ─────────────────────────────────────────────────────────────
public record RegistrationQrDto(
    string RegistrationUrl,
    string QrImageBase64
);

public record ApiResponse<T>(bool Success, string Message, T? Data = default);
public record ApiError(bool Success, string Message, Dictionary<string, string[]>? Errors = null);