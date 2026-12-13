using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

public record SendAiChatMessageDto(
    [Required]
    [StringLength(2000, MinimumLength = 1)]
    string Message,

    int? ConversationId = null,
    double? Latitude = null,
    double? Longitude = null
);

public record AiChatMessageDto(
    int Id,
    string Role,
    string Content,
    DateTime CreatedAtUtc
);

public record SendAiChatMessageResultDto(
    int ConversationId,
    AiChatMessageDto UserMessage,
    AiChatMessageDto Reply,
    string? ToolUsed
);

public record AiChatHistoryDto(
    int? ConversationId,
    IReadOnlyList<AiChatMessageDto> Messages
);

public record AiChatSuggestionsDto(
    IReadOnlyList<string> Questions
);
