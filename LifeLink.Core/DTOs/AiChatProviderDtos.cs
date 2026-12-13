namespace LifeLink.Core.DTOs;

public record ChatToolCall(
    string Id,
    string Name,
    string ArgumentsJson
);

public record ChatMessageDto(
    string Role,
    string Content,
    string? ToolCallId = null,
    string? ToolName = null,
    IReadOnlyList<ChatToolCall>? ToolCalls = null
);

public record ChatToolDefinition(
    string Name,
    string Description,
    string ParametersJsonSchema
);

public record ChatCompletionResult(
    string? Content,
    IReadOnlyList<ChatToolCall> ToolCalls
);
