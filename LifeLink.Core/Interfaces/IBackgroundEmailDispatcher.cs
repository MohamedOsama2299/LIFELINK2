namespace LifeLink.Core.Interfaces;

/// <summary>
/// Enqueues asynchronous email delivery onto the background job queue.
/// </summary>
public interface IBackgroundEmailDispatcher
{
    void EnqueueEmail(string toEmail, string subject, string htmlBody);
}
