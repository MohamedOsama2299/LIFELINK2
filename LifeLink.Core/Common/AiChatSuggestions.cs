namespace LifeLink.Core.Common;

/// <summary>
/// Suggested starter questions displayed on the AI Health Assistant empty state.
/// </summary>
public static class AiChatSuggestions
{
    public static readonly IReadOnlyList<string> Questions =
    [
        "What blood types are compatible with mine?",
        "How do I donate blood?",
        "Am I eligible to donate?",
        "What happens after I donate?"
    ];
}
