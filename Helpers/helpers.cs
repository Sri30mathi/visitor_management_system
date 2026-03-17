using Host = VisitorManagement.API.Models.Host; 
using System.Security.Cryptography;
using QRCoder;
using VisitorManagement.API.DTOs;
using VisitorManagement.API.Models;

namespace VisitorManagement.API.Helpers;

// ─────────────────────────────────────────────────────────
//  QR Token Generator
//  Format: VMS-{5-char base36 epoch}-{6-char hex random}
//  Example: VMS-3A9KF-4D2C1E
// ─────────────────────────────────────────────────────────
public static class QrTokenHelper
{
    private static readonly char[] Base36 =
        "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray();

    public static string Generate()
    {
        var epoch    = (long)(DateTime.UtcNow - new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        var epochB36 = ToBase36(epoch, 5);
        var rnd      = Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToUpper();
        return $"VMS-{epochB36}-{rnd}";
    }

    private static string ToBase36(long value, int minLength)
    {
        var result = new char[12];
        var pos    = 12;
        do { result[--pos] = Base36[value % 36]; value /= 36; } while (value > 0);
        var s = new string(result, pos, 12 - pos);
        return s.PadLeft(minLength, '0')[^minLength..];
    }
}

// ─────────────────────────────────────────────────────────
//  QR Image Generator (returns base64 PNG)
// ─────────────────────────────────────────────────────────
public static class QrImageHelper
{
    public static string GenerateBase64Png(string content, int pixelsPerModule = 6)
    {
        using var gen  = new QRCodeGenerator();
        var data       = gen.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        // Base64InsertLineBreaks is the default — use None so Flutter can decode without stripping newlines
        return Convert.ToBase64String(code.GetGraphic(pixelsPerModule), Base64FormattingOptions.None);
    }
}

// ─────────────────────────────────────────────────────────
//  PII Masking helpers
// ─────────────────────────────────────────────────────────
public static class MaskHelper
{
    public static string MaskMobile(string m) =>
        m.Length >= 4 ? $"••••••{m[^4..]}" : "••••";

    public static string? MaskEmail(string? e)
    {
        if (e is null) return null;
        var at = e.IndexOf('@');
        return at > 2 ? $"{e[..2]}••••{e[at..]}" : $"••{e[at..]}";
    }
}

// ─────────────────────────────────────────────────────────
//  Entity → DTO mapping helpers
// ─────────────────────────────────────────────────────────
public static class MappingHelper
{
    // VisitorEntry → VisitorEntryDto (list view — masked PII)
    public static VisitorEntryDto ToDto(VisitorEntry v)
    {
        var host = v.Host;
        int? dur = v.CheckInTime.HasValue && v.CheckOutTime.HasValue
            ? (int)v.CheckOutTime.Value.Subtract(v.CheckInTime.Value).TotalMinutes : null;

        return new VisitorEntryDto(
            v.EntryId,
            v.VisitorName,
            MaskHelper.MaskMobile(v.Mobile),
            MaskHelper.MaskEmail(v.Email),
            v.Company,
            v.Purpose,
            v.HostId,
            host?.Name       ?? string.Empty,
            host?.Department ?? string.Empty,
            v.VisitDateTime,
            v.Status.ToString(),
            v.QrToken,
            v.IdType,
            v.IdNumber,
            v.CheckInTime,
            v.CheckOutTime,
            v.Remarks,
            v.PhotoUrl,
            v.CreatedAt,
            dur
        );
    }

    // VisitorEntry → VisitorEntryDetailDto (detail view — full PII + timeline)
    public static VisitorEntryDetailDto ToDetailDto(VisitorEntry v)
    {
        var host = v.Host;
        int? dur = v.CheckInTime.HasValue && v.CheckOutTime.HasValue
            ? (int)v.CheckOutTime.Value.Subtract(v.CheckInTime.Value).TotalMinutes : null;

        return new VisitorEntryDetailDto(
            v.EntryId,
            v.VisitorName,
            v.Mobile,
            v.Email,
            v.Company,
            v.Purpose,
            v.HostId,
            host?.Name       ?? string.Empty,
            host?.Department ?? string.Empty,
            host?.Phone,
            host?.Email,
            v.VisitDateTime,
            v.Status.ToString(),
            v.QrToken,
            v.IdType,
            v.IdNumber,
            v.CheckInTime,
            v.CheckOutTime,
            v.Remarks,
            v.PhotoUrl,
            v.CreatedAt,
            dur,
            v.VisitEvents.OrderBy(e => e.EventTime)
                .Select(e => new VisitEventDto(e.EventId, e.EventType.ToString(), e.EventTime, e.Notes))
                .ToList()
        );
    }

    // Host → HostDto
    public static HostDto ToDto(Host h, int totalVisitors = 0) =>
        new(h.HostId, h.Name, h.Email, h.Phone, h.Department, h.IsActive, totalVisitors);
}