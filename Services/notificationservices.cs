using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;

namespace VisitorManagement.API.Services;

// ─────────────────────────────────────────────────────────────
//  Payload
// ─────────────────────────────────────────────────────────────
public record NotificationPayload(
    string   VisitorName,
    string   Mobile,
    string?  Email,
    string?  Company,
    string   Purpose,
    string   HostName,
    string   HostDepartment,
    string   QrToken,
    string   QrImageBase64,
    DateTime EventTime
);

// ─────────────────────────────────────────────────────────────
//  Interface
// ─────────────────────────────────────────────────────────────
public interface INotificationService
{
    Task SendRegistrationNotificationAsync(NotificationPayload payload);
    Task SendCheckInNotificationAsync(NotificationPayload payload);
}

// ─────────────────────────────────────────────────────────────
//  Implementation
// ─────────────────────────────────────────────────────────────
public class NotificationService : INotificationService
{
    private readonly IConfiguration               _cfg;
    private readonly ILogger<NotificationService> _log;
    private readonly IHttpClientFactory           _http;

    public NotificationService(
        IConfiguration cfg,
        ILogger<NotificationService> log,
        IHttpClientFactory http)
    {
        _cfg  = cfg;
        _log  = log;
        _http = http;
    }

    // ── Registration ─────────────────────────────────────────
    public async Task SendRegistrationNotificationAsync(NotificationPayload p)
    {
        _log.LogInformation("Sending registration notifications to {Name}", p.VisitorName);
        await Task.WhenAll(
            TrySendEmailAsync(p, isCheckIn: false),
            TrySendWhatsAppAsync(p, isCheckIn: false)
        );
    }

    // ── Check-In ─────────────────────────────────────────────
    public async Task SendCheckInNotificationAsync(NotificationPayload p)
    {
        _log.LogInformation("Sending check-in notifications to {Name}", p.VisitorName);
        await Task.WhenAll(
            TrySendEmailAsync(p, isCheckIn: true),
            TrySendWhatsAppAsync(p, isCheckIn: true)
        );
    }

    // ─────────────────────────────────────────────────────────
    //  EMAIL
    // ─────────────────────────────────────────────────────────
    private async Task TrySendEmailAsync(NotificationPayload p, bool isCheckIn)
    {
        if (string.IsNullOrWhiteSpace(p.Email))
        {
            _log.LogWarning("EMAIL SKIPPED — visitor {Name} has no email address.", p.VisitorName);
            return;
        }

        var sec  = _cfg.GetSection("Notifications:Email");
        var host = sec["SmtpHost"]    ?? "smtp.gmail.com";
        var port = int.Parse(sec["SmtpPort"] ?? "587");
        var user = sec["Username"]    ?? "";
        var pass = sec["Password"]    ?? "";
        var from = sec["FromAddress"] ?? user;
        var name = sec["FromName"]    ?? "Visitor Management System";

        // Guard: detect unconfigured placeholders
        if (string.IsNullOrWhiteSpace(user) || user.Contains("your-email"))
        {
            _log.LogWarning("EMAIL SKIPPED — Notifications:Email:Username is not configured in appsettings.json.");
            return;
        }
        if (string.IsNullOrWhiteSpace(pass) || pass.Contains("your-app-password"))
        {
            _log.LogWarning("EMAIL SKIPPED — Notifications:Email:Password is not configured in appsettings.json.");
            return;
        }

        _log.LogInformation("EMAIL attempting → To:{To}  Via:{Host}:{Port}  From:{From}",
            p.Email, host, port, from);

        try
        {
            var subject = isCheckIn
                ? $"Check-In Confirmed - {p.VisitorName}"
                : $"Your Visit QR Code - {p.VisitorName}";

            using var smtp = new SmtpClient(host, port)
            {
                EnableSsl        = true,
                DeliveryMethod   = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Credentials      = new NetworkCredential(user, pass),
                Timeout          = 20000,   // 20 seconds
            };

            var msg = new MailMessage
            {
                From       = new MailAddress(from, name),
                Subject    = subject,
                Body       = BuildEmailHtml(p, isCheckIn),
                IsBodyHtml = true,
            };
            msg.To.Add(p.Email);

            await smtp.SendMailAsync(msg);
            _log.LogInformation("EMAIL SENT to {Email} — subject: {Subject}", p.Email, subject);
        }
        catch (System.Net.Mail.SmtpException smtpEx)
        {
            _log.LogError(smtpEx,
                "EMAIL FAILED (SmtpException) — StatusCode:{Code}  To:{To}  " +
                "Check: (1) Gmail App Password used? (2) 2FA enabled on Gmail? " +
                "(3) Less Secure Apps or App Password generated?",
                smtpEx.StatusCode, p.Email);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "EMAIL FAILED (Exception) — To:{To}  Message:{Msg}",
                p.Email, ex.Message);
        }
    }

    // ─────────────────────────────────────────────────────────
    //  WHATSAPP via Meta Cloud API
    // ─────────────────────────────────────────────────────────
    private async Task TrySendWhatsAppAsync(NotificationPayload p, bool isCheckIn)
    {
        try
        {
            var sec        = _cfg.GetSection("Notifications:WhatsApp");
            var token      = sec["AccessToken"]   ?? "";
            var phoneNumId = sec["PhoneNumberId"] ?? "";

            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(phoneNumId))
            {
                _log.LogDebug("WhatsApp skipped — not configured.");
                return;
            }

            var to     = NormaliseMobile(p.Mobile);
            var client = _http.CreateClient("WhatsApp");
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", token);

            var msgUrl = $"https://graph.facebook.com/v19.0/{phoneNumId}/messages";

            // 1️⃣ Send text with visitor details
            var textMsg = BuildWhatsAppText(p, isCheckIn);
            var textPayload = JsonSerializer.Serialize(new
            {
                messaging_product = "whatsapp",
                to,
                type = "text",
                text = new { body = textMsg }
            });

            var textResp = await client.PostAsync(msgUrl,
                new StringContent(textPayload, Encoding.UTF8, "application/json"));

            if (!textResp.IsSuccessStatusCode)
            {
                var err = await textResp.Content.ReadAsStringAsync();
                _log.LogWarning("WhatsApp text failed for {To}: {Err}", to, err);
                return;
            }

            // 2️⃣ Upload QR image then send as media
            var mediaId = await UploadWhatsAppMediaAsync(client, phoneNumId, p.QrImageBase64);
            if (!string.IsNullOrEmpty(mediaId))
            {
                var imgPayload = JsonSerializer.Serialize(new
                {
                    messaging_product = "whatsapp",
                    to,
                    type  = "image",
                    image = new
                    {
                        id      = mediaId,
                        caption = "📷 Scan this QR code at reception to check in / check out."
                    }
                });

                await client.PostAsync(msgUrl,
                    new StringContent(imgPayload, Encoding.UTF8, "application/json"));
            }

            _log.LogInformation("📱 WhatsApp sent to {To} [{Action}]", to, isCheckIn ? "CheckIn" : "Registration");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "WhatsApp send failed for {Mobile}", p.Mobile);
        }
    }

    private static async Task<string?> UploadWhatsAppMediaAsync(
        HttpClient client, string phoneNumId, string qrBase64)
    {
        try
        {
            var uploadUrl  = $"https://graph.facebook.com/v19.0/{phoneNumId}/media";
            var imageBytes = Convert.FromBase64String(qrBase64);

            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("whatsapp"),    "messaging_product");
            form.Add(new StringContent("image/png"),   "type");
            form.Add(new ByteArrayContent(imageBytes), "file", "qrcode.png");

            var resp = await client.PostAsync(uploadUrl, form);
            if (!resp.IsSuccessStatusCode) return null;

            var body   = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.GetProperty("id").GetString();
        }
        catch { return null; }
    }

    // ─────────────────────────────────────────────────────────
    //  TEXT BUILDERS
    // ─────────────────────────────────────────────────────────
    private static string BuildWhatsAppText(NotificationPayload p, bool isCheckIn)
    {
        var time   = p.EventTime.ToLocalTime().ToString("dd MMM yyyy, hh:mm tt");
        var action = isCheckIn ? "✅ You have been *checked in*" : "🎟️ Your visit has been *registered*";
        var comp   = string.IsNullOrEmpty(p.Company) ? "" : $" ({p.Company})";

        return $"""
{action} at our premises.

👤 *Visitor:*  {p.VisitorName}{comp}
🏢 *Host:*     {p.HostName} — {p.HostDepartment}
📋 *Purpose:*  {p.Purpose}
🕐 *Time:*     {time}
🔑 *Token:*    {p.QrToken}

The QR code image follows this message.
Scan it at reception for check-in / check-out.

_Visitor Management System — Automated Message_
""";
    }

    private static string BuildEmailHtml(NotificationPayload p, bool isCheckIn)
    {
        var time      = p.EventTime.ToLocalTime().ToString("dd MMM yyyy, hh:mm tt");
        var heading   = isCheckIn ? "Check-In Confirmed" : "Your Visit is Registered";
        var subtext   = isCheckIn
            ? "You have successfully checked in. Keep this QR code — you will need it to check out."
            : "Your visit has been registered. Present the QR code below at reception to check in.";
        var comp      = string.IsNullOrEmpty(p.Company) ? "" : " &nbsp;&middot;&nbsp; " + p.Company;
        var qrDataUri = "data:image/png;base64," + p.QrImageBase64;
        var badgeBg   = isCheckIn ? "#15803D" : "#2563A8";
        var badgeText = isCheckIn ? "CHECKED IN" : "REGISTERED";

        // Use string.Concat to avoid interpolation conflicts with CSS curly braces
        var css = string.Concat(
            "* { box-sizing: border-box; margin: 0; padding: 0; }\n",
            "body { font-family: 'Segoe UI', Arial, sans-serif; background: #EEF2FF; padding: 24px; }\n",
            ".wrap { max-width: 540px; margin: 0 auto; }\n",
            ".card { background: #fff; border-radius: 14px; overflow: hidden; box-shadow: 0 4px 20px rgba(0,0,0,.09); }\n",
            ".hdr  { background: #1E3A5F; padding: 28px 32px; }\n",
            ".hdr h1 { color: #fff; font-size: 19px; font-weight: 700; margin-bottom: 4px; }\n",
            ".hdr p  { color: #9BB5CC; font-size: 12px; }\n",
            ".badge  { display: inline-block; background: " + badgeBg + "; color: #fff; font-size: 10px; font-weight: 700; letter-spacing: 1.5px; padding: 4px 12px; border-radius: 20px; margin-top: 10px; }\n",
            ".body   { padding: 28px 32px; }\n",
            ".info-box { background: #F0F6FF; border-left: 4px solid #2563A8; padding: 12px 16px; border-radius: 6px; margin-bottom: 22px; font-size: 13px; color: #1E3A5F; line-height: 1.6; }\n",
            "table { width: 100%; border-collapse: collapse; margin-bottom: 24px; }\n",
            "td    { padding: 9px 0; border-bottom: 1px solid #EEF2F7; font-size: 13.5px; }\n",
            ".lbl  { color: #7B90A4; width: 36%; font-weight: 600; }\n",
            ".val  { color: #1A2B3C; }\n",
            ".qr-box { text-align: center; background: #F8FAFD; border: 1px solid #D0DCE8; border-radius: 10px; padding: 22px; }\n",
            ".qr-box img { width: 200px; height: 200px; border-radius: 6px; }\n",
            ".token { display: inline-block; margin-top: 12px; font-family: monospace; font-size: 13px; letter-spacing: 2px; background: #EBF4FB; color: #2563A8; padding: 6px 18px; border-radius: 20px; font-weight: 700; }\n",
            ".foot  { background: #F8FAFD; padding: 14px 32px; border-top: 1px solid #EEF2F7; font-size: 11px; color: #9BB5CC; text-align: center; line-height: 1.6; }\n"
        );

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("<meta charset=\"UTF-8\"/>");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"/>");
        sb.AppendLine($"<title>{heading}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine(css);
        sb.AppendLine("</style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("<div class=\"wrap\">");
        sb.AppendLine("  <div class=\"card\">");

        // Header
        sb.AppendLine("    <div class=\"hdr\">");
        sb.AppendLine("      <h1>Visitor Management System</h1>");
        sb.AppendLine("      <p>Automated notification</p>");
        sb.AppendLine($"      <div class=\"badge\">{badgeText}</div>");
        sb.AppendLine("    </div>");

        // Body
        sb.AppendLine("    <div class=\"body\">");
        sb.AppendLine($"      <div class=\"info-box\">{subtext}</div>");
        sb.AppendLine("      <table>");
        sb.AppendLine("        <tr>");
        sb.AppendLine("          <td class=\"lbl\">Visitor</td>");
        sb.AppendLine($"          <td class=\"val\"><strong>{p.VisitorName}</strong>{comp}</td>");
        sb.AppendLine("        </tr>");
        sb.AppendLine("        <tr>");
        sb.AppendLine("          <td class=\"lbl\">Host</td>");
        sb.AppendLine($"          <td class=\"val\">{p.HostName} &nbsp;&middot;&nbsp; {p.HostDepartment}</td>");
        sb.AppendLine("        </tr>");
        sb.AppendLine("        <tr>");
        sb.AppendLine("          <td class=\"lbl\">Purpose</td>");
        sb.AppendLine($"          <td class=\"val\">{p.Purpose}</td>");
        sb.AppendLine("        </tr>");
        sb.AppendLine("        <tr>");
        sb.AppendLine("          <td class=\"lbl\">Date &amp; Time</td>");
        sb.AppendLine($"          <td class=\"val\">{time}</td>");
        sb.AppendLine("        </tr>");
        sb.AppendLine("        <tr>");
        sb.AppendLine("          <td class=\"lbl\">QR Token</td>");
        sb.AppendLine($"          <td class=\"val\" style=\"font-family:monospace;color:#2563A8;font-weight:700\">{p.QrToken}</td>");
        sb.AppendLine("        </tr>");
        sb.AppendLine("      </table>");

        // QR box
        sb.AppendLine("      <div class=\"qr-box\">");
        sb.AppendLine("        <p style=\"font-size:13px;font-weight:600;color:#4A5E72;margin-bottom:14px\">Scan at reception</p>");
        sb.AppendLine($"        <img src=\"{qrDataUri}\" alt=\"QR Code\"/>");
        sb.AppendLine("        <br/>");
        sb.AppendLine($"        <span class=\"token\">{p.QrToken}</span>");
        sb.AppendLine("      </div>");

        sb.AppendLine("    </div>"); // .body

        // Footer
        sb.AppendLine("    <div class=\"foot\">");
        sb.AppendLine("      This is an automated message from the Visitor Management System.<br/>");
        sb.AppendLine("      Please do not reply to this email.");
        sb.AppendLine("    </div>");

        sb.AppendLine("  </div>"); // .card
        sb.AppendLine("</div>");   // .wrap
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");

        return sb.ToString();
    }

    // ─────────────────────────────────────────────────────────
    //  Utility
    // ─────────────────────────────────────────────────────────
    private static string NormaliseMobile(string mobile)
    {
        var digits = new string(mobile.Where(char.IsDigit).ToArray());
        if (digits.Length >= 12) return digits;
        if (digits.Length == 10) return "91" + digits;   // India default
        return digits;
    }
}