namespace LifeLink.Core.Entities;

/// <summary>
/// Represents an in-app notification delivered to a LifeLink user.
/// Inherits audit fields (Id, CreatedAt, UpdatedAt, IsDeleted, DeletedAt) from BaseEntity.
/// </summary>
public class Notification : BaseEntity
{
    /// <summary>Short heading displayed in the notification list.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Full notification body text.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>False until the user explicitly marks the notification as read.</summary>
    public bool IsRead { get; set; } = false;

    // ── Foreign key & navigation ─────────────────────────────────────────────────

    /// <summary>The user this notification belongs to.</summary>
    public int UserId { get; set; }

    public User? User { get; set; }
}
