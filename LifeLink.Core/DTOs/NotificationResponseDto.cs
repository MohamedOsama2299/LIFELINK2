namespace LifeLink.Core.DTOs;

/// <summary>
/// Response shape for a single notification returned to the client.
/// </summary>
public record NotificationResponseDto(
    int Id,
    string Title,
    string Message,
    bool IsRead,
    DateTime CreatedAt
);
