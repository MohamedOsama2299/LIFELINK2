using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Application service for AI Health Assistant chat, history, and starter suggestions.
/// </summary>
public interface IAiChatService
{
    Task<SendAiChatMessageResultDto> SendMessageAsync(
        int userId,
        SendAiChatMessageDto dto,
        CancellationToken ct = default);

    Task<AiChatHistoryDto> GetHistoryAsync(
        int userId,
        int? conversationId,
        CancellationToken ct = default);

    Task ClearHistoryAsync(
        int userId,
        int? conversationId,
        CancellationToken ct = default);

    IReadOnlyList<string> GetSuggestedQuestions();
}
