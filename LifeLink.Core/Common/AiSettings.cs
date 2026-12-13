namespace LifeLink.Core.Common;

/// <summary>
/// Configuration options for the AI Health Assistant chat provider.
/// </summary>
public class AiSettings
{
    public const string SectionName = "AiSettings";

    public string Provider { get; set; } = "OpenAI";
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gpt-4o-mini";
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";
    public int MaxTokens { get; set; } = 700;
    public double Temperature { get; set; } = 0.3;
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxToolIterations { get; set; } = 4;
    public int MaxHistoryMessages { get; set; } = 20;
    public int MaxMessageLength { get; set; } = 2000;
}
