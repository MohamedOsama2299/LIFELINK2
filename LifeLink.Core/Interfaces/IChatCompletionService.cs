using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Provider-agnostic LLM chat completion abstraction supporting tool calling.
/// </summary>
public interface IChatCompletionService
{
    Task<ChatCompletionResult> CompleteAsync(
        IReadOnlyList<ChatMessageDto> messages,
        IReadOnlyList<ChatToolDefinition> tools,
        CancellationToken ct = default);
}
