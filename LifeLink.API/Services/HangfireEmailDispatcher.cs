using Hangfire;
using LifeLink.Core.Interfaces;

namespace LifeLink.API.Services;

/// <summary>
/// Hangfire-backed implementation of <see cref="IBackgroundEmailDispatcher"/>.
/// </summary>
public class HangfireEmailDispatcher(IBackgroundJobClient backgroundJobClient) : IBackgroundEmailDispatcher
{
    public void EnqueueEmail(string toEmail, string subject, string htmlBody)
    {
        backgroundJobClient.Enqueue<IEmailService>(
            emailService => emailService.SendEmailAsync(toEmail, subject, htmlBody, CancellationToken.None));
    }
}
