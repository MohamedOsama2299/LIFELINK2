namespace LifeLink.Core.Entities;

/// <summary>
/// Base class for all domain entities.
/// Provides common auditing properties and soft-delete support.
/// </summary>
public abstract class BaseEntity
{
    public int Id { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public bool IsDeleted { get; set; } = false;
    public DateTime? DeletedAt { get; set; }
}
