namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for dispatching emails, notification alerts, and password reset codes.
/// </summary>
public interface IEmailService
{
    /// <summary>
    /// Sends a general HTML email message.
    /// </summary>
    Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default);

    /// <summary>
    /// Formats and sends a password reset OTP code email using the branded HTML template.
    /// </summary>
    Task SendPasswordResetCodeAsync(string toEmail, string resetCode, string? recipientName = null, CancellationToken ct = default);
}
