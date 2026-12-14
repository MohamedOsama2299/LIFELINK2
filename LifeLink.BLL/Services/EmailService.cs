using System.Net;
using LifeLink.Core.Common;
using LifeLink.Core.Interfaces;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace LifeLink.BLL.Services
{
    public class EmailService(
        IOptions<EmailSettings> emailOptions,
        ILogger<EmailService> logger) : IEmailService
    {
        private readonly EmailSettings _settings = emailOptions.Value;

        /// <summary>
        /// Resolves the effective SMTP password securely from EmailSettings, Environment Variables,
        /// or User Secrets, stripping any grouping spaces.
        /// </summary>
        private string GetEffectiveAppPassword()
        {
            var rawPassword = !string.IsNullOrWhiteSpace(_settings.AppPassword)
                ? _settings.AppPassword
                : (Environment.GetEnvironmentVariable("SMTP_APP_PASSWORD")
                   ?? Environment.GetEnvironmentVariable("SMTP_PASSWORD")
                   ?? Environment.GetEnvironmentVariable("EmailSettings__AppPassword")
                   ?? string.Empty);

            return rawPassword.Replace(" ", "").Trim();
        }

        public async Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(toEmail);
            ArgumentException.ThrowIfNullOrWhiteSpace(subject);

            var effectiveAppPassword = GetEffectiveAppPassword();

            // Check if SMTP settings are unconfigured or placeholder
            if (string.IsNullOrWhiteSpace(_settings.SenderEmail) ||
                string.IsNullOrWhiteSpace(effectiveAppPassword) ||
                effectiveAppPassword.Contains("your-app-password-here", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("EmailSettings are unconfigured or contain placeholder credentials. Simulating email dispatch to '{ToEmail}'. Subject: '{Subject}'", toEmail, subject);
                return;
            }

            try
            {
                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(_settings.SenderName, _settings.SenderEmail));
                message.To.Add(MailboxAddress.Parse(toEmail));
                message.Subject = subject;

                var bodyBuilder = new BodyBuilder
                {
                    HtmlBody = htmlBody
                };
                message.Body = bodyBuilder.ToMessageBody();

                using var client = new SmtpClient();

                // Select security option based on port configuration
                var socketOption = _settings.SmtpPort switch
                {
                    465 => SecureSocketOptions.SslOnConnect,
                    587 => SecureSocketOptions.StartTls,
                    _ => _settings.EnableSsl ? SecureSocketOptions.Auto : SecureSocketOptions.None
                };

                await client.ConnectAsync(_settings.SmtpServer, _settings.SmtpPort, socketOption, ct);

                if (!string.IsNullOrWhiteSpace(effectiveAppPassword))
                {
                    await client.AuthenticateAsync(_settings.SenderEmail, effectiveAppPassword, ct);
                }

                await client.SendAsync(message, ct);
                await client.DisconnectAsync(true, ct);

                logger.LogInformation("Email successfully sent to '{ToEmail}' with subject '{Subject}'", toEmail, subject);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to send email to '{ToEmail}' with subject '{Subject}'. Error: {Message}", toEmail, subject, ex.Message);
                throw new InvalidOperationException($"Failed to deliver email: {ex.Message}", ex);
            }
        }

        public async Task SendPasswordResetCodeAsync(string toEmail, string resetCode, string? recipientName = null, CancellationToken ct = default)
        {
            var greetingName = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(recipientName) ? "Valued Member" : recipientName.Trim());
            var encodedCode = WebUtility.HtmlEncode(resetCode);
            var subject = "LifeLink - Password Reset Code";

            var htmlTemplate = $@"<!DOCTYPE html>
<html lang=""en"">
<head>
  <meta charset=""UTF-8"">
  <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
  <title>Password Reset - LifeLink</title>
</head>
<body style=""margin: 0; padding: 0; background-color: #f4f6f8; font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; color: #333333;"">
  <table role=""presentation"" border=""0"" cellpadding=""0"" cellspacing=""0"" width=""100%"" style=""min-width: 100%; background-color: #f4f6f8; padding: 40px 10px;"">
    <tr>
      <td align=""center"">
        <table role=""presentation"" border=""0"" cellpadding=""0"" cellspacing=""0"" width=""100%"" style=""max-width: 580px; background-color: #ffffff; border-radius: 12px; overflow: hidden; box-shadow: 0 4px 16px rgba(0,0,0,0.08);"">
          <!-- Header -->
          <tr>
            <td style=""background: linear-gradient(135deg, #e53935 0%, #b71c1c 100%); padding: 32px 24px; text-align: center; color: #ffffff;"">
              <h1 style=""margin: 0; font-size: 26px; font-weight: 700; letter-spacing: 0.5px;"">🩸 LifeLink</h1>
              <p style=""margin: 6px 0 0; font-size: 14px; opacity: 0.9;"">Blood Donation & Healthcare Network</p>
            </td>
          </tr>

          <!-- Content Body -->
          <tr>
            <td style=""padding: 36px 32px;"">
              <h2 style=""margin-top: 0; color: #1a1a1a; font-size: 20px; font-weight: 600;"">Password Reset Request</h2>
              <p style=""font-size: 15px; line-height: 1.6; color: #555555; margin-bottom: 24px;"">
                Hello <strong>{greetingName}</strong>,<br>
                We received a request to reset your password for your LifeLink account. Please enter the following 6-digit verification code to complete the process:
              </p>

              <!-- OTP Box -->
              <div style=""background: #fff5f5; border: 2px dashed #e53935; border-radius: 10px; padding: 22px; text-align: center; margin: 28px 0;"">
                <span style=""font-family: 'Courier New', Courier, monospace; font-size: 34px; font-weight: 800; color: #c62828; letter-spacing: 8px; display: inline-block;"">
                  {encodedCode}
                </span>
              </div>

              <!-- Expiry Alert -->
              <p style=""font-size: 13px; line-height: 1.5; color: #757575; margin-bottom: 18px;"">
                ⏱️ <strong>This code will expire in 15 minutes.</strong><br>
                If you did not make this request, you can safely ignore this email. Your account remains secure and no changes have been made.
              </p>
            </td>
          </tr>

          <!-- Footer -->
          <tr>
            <td style=""background-color: #fafafa; border-top: 1px solid #eeeeee; padding: 20px 32px; text-align: center; font-size: 12px; color: #888888;"">
              <p style=""margin: 0;"">© 2026 LifeLink Platform. Every Drop Counts. Every Life Matters.</p>
              <p style=""margin: 4px 0 0;"">This is an automated message, please do not reply to this email.</p>
            </td>
          </tr>
        </table>
      </td>
    </tr>
  </table>
</body>
</html>";

            // Log dispatch event only — never log OTP values to prevent credential leakage in log aggregators.
            logger.LogInformation("Password reset OTP dispatched to {Email}. Code expires in 15 minutes.", toEmail);

            await SendEmailAsync(toEmail, subject, htmlTemplate, ct);
        }
    }
}
