namespace LifeLink.Core.Common;

/// <summary>
/// SMTP and Email configuration options.
/// </summary>
public class EmailSettings
{
    public const string SectionName = "EmailSettings";

    public string SmtpServer { get; set; } = "smtp.gmail.com";
    public int SmtpPort { get; set; } = 587;
    public string SenderName { get; set; } = "LifeLink";
    public string SenderEmail { get; set; } = string.Empty;

    private string _appPassword = string.Empty;

    /// <summary>
    /// SMTP App Password. Automatically strips whitespace/groupings so Google App Passwords
    /// (e.g. "abcd efgh ijkl mnop") are normalized to "abcdefghijklmnop".
    /// </summary>
    public string AppPassword
    {
        get => _appPassword;
        set => _appPassword = value?.Replace(" ", "").Trim() ?? string.Empty;
    }

    public bool EnableSsl { get; set; } = true;
}
