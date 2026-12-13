namespace LifeLink.Core.Entities;

/// <summary>
/// Represents a single message within an <see cref="AiConversation"/>.
/// </summary>
public class AiMessage : BaseEntity
{
    public int ConversationId { get; set; }
    public AiConversation? Conversation { get; set; }

    public string Role { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string? ToolName { get; set; }
}
