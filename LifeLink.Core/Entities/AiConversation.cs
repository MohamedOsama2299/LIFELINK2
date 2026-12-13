namespace LifeLink.Core.Entities;

/// <summary>
/// Represents an AI Health Assistant conversation owned by a single user.
/// </summary>
public class AiConversation : BaseEntity
{
    public int UserId { get; set; }
    public User? User { get; set; }

    public string Title { get; set; } = string.Empty;
    public DateTime LastMessageAtUtc { get; set; }

    public ICollection<AiMessage> Messages { get; set; } = new List<AiMessage>();
}
