namespace LifeLink.Core.Common;

/// <summary>
/// Urgency level constants and normalization helpers for donation requests.
/// Maps both frontend ("Low", "Medium", "High", "Critical") and backend
/// ("Normal", "Urgent", "Critical") vocabularies into canonical levels.
/// </summary>
public static class UrgencyLevels
{
    public const string Normal = "Normal";
    public const string Urgent = "Urgent";
    public const string Critical = "Critical";

    public static readonly string[] Canonical =
    [
        Normal,
        Urgent,
        Critical
    ];

    public static readonly string[] AcceptedInputs =
    [
        "Low",
        "Medium",
        "High",
        "Critical",
        "Normal",
        "Urgent"
    ];

    public static bool TryNormalize(string? urgencyLevel, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(urgencyLevel))
        {
            return false;
        }

        switch (urgencyLevel.Trim().ToLowerInvariant())
        {
            case "low":
            case "normal":
                normalized = Normal;
                return true;

            case "medium":
            case "high":
            case "urgent":
                normalized = Urgent;
                return true;

            case "critical":
                normalized = Critical;
                return true;

            default:
                return false;
        }
    }

    public static bool IsValid(string? urgencyLevel) =>
        TryNormalize(urgencyLevel, out _);
}
