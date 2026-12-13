using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Exceptions;
using LifeLink.Core.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LifeLink.BLL.Services;

/// <summary>
/// OpenAI-compatible implementation of <see cref="IChatCompletionService"/> using typed <see cref="HttpClient"/>.
/// </summary>
public class OpenAiChatCompletionService(
    HttpClient httpClient,
    IOptions<AiSettings> settingsOptions,
    ILogger<OpenAiChatCompletionService> logger) : IChatCompletionService
{
    private static int _missingKeyWarned;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly AiSettings _settings = settingsOptions.Value;

    public async Task<ChatCompletionResult> CompleteAsync(
        IReadOnlyList<ChatMessageDto> messages,
        IReadOnlyList<ChatToolDefinition> tools,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.ApiKey))
        {
            if (Interlocked.Exchange(ref _missingKeyWarned, 1) == 0)
            {
                logger.LogWarning("AiSettings:ApiKey is not configured. AI Health Assistant requests will return 503.");
            }

            throw new AiProviderException("The AI assistant is not configured yet.");
        }

        var baseUrl = string.IsNullOrWhiteSpace(_settings.BaseUrl)
            ? "https://api.openai.com/v1"
            : _settings.BaseUrl.TrimEnd('/');
        var endpoint = $"{baseUrl}/chat/completions";

        var openAiMessages = messages.Select(MapMessage).ToList();
        var openAiTools = tools.Count > 0
            ? tools.Select(t => new OpenAiTool
            {
                Type = "function",
                Function = new OpenAiToolFunction
                {
                    Name = t.Name,
                    Description = t.Description,
                    Parameters = JsonSerializer.Deserialize<JsonElement>(t.ParametersJsonSchema)
                }
            }).ToList()
            : null;

        var requestPayload = new OpenAiChatRequest
        {
            Model = _settings.Model,
            Messages = openAiMessages,
            Tools = openAiTools,
            ToolChoice = openAiTools is not null ? "auto" : null,
            Temperature = _settings.Temperature,
            MaxTokens = _settings.MaxTokens
        };

        var jsonBody = JsonSerializer.Serialize(requestPayload, JsonOptions);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);

        var timeoutSeconds = _settings.TimeoutSeconds > 0 ? _settings.TimeoutSeconds : 30;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, timeoutCts.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("AI provider request timed out after {TimeoutSeconds}s.", timeoutSeconds);
            throw new TimeoutException("The AI assistant timed out while generating a response.", ex);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "HTTP error calling AI provider.");
            throw new AiProviderException("Unable to reach the AI assistant right now. Please try again later.", ex);
        }

        using (response)
        {
            var responseBody = await response.Content.ReadAsStringAsync(timeoutCts.Token);

            if (!response.IsSuccessStatusCode)
            {
                var truncated = responseBody.Length > 300 ? responseBody[..300] : responseBody;
                logger.LogWarning(
                    "AI provider returned HTTP {StatusCode}. Body snippet: {Body}",
                    (int)response.StatusCode,
                    truncated);
                throw new AiProviderException("The AI assistant is temporarily unavailable. Please try again later.");
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<OpenAiChatResponse>(responseBody, JsonOptions);
                var message = parsed?.Choices?.FirstOrDefault()?.Message;

                if (message is null)
                {
                    throw new AiProviderException("The AI assistant returned an empty response.");
                }

                var toolCalls = message.ToolCalls?
                    .Where(tc => !string.IsNullOrWhiteSpace(tc.Id) && tc.Function is not null)
                    .Select(tc => new ChatToolCall(
                        tc.Id!,
                        tc.Function!.Name ?? string.Empty,
                        tc.Function.Arguments ?? "{}"))
                    .ToList() ?? [];

                return new ChatCompletionResult(message.Content, toolCalls);
            }
            catch (JsonException ex)
            {
                logger.LogWarning(ex, "Failed to parse AI provider JSON response.");
                throw new AiProviderException("The AI assistant returned an invalid response.", ex);
            }
        }
    }

    private static OpenAiMessage MapMessage(ChatMessageDto m)
    {
        if (string.Equals(m.Role, "tool", StringComparison.OrdinalIgnoreCase))
        {
            return new OpenAiMessage
            {
                Role = "tool",
                Content = m.Content,
                ToolCallId = m.ToolCallId
            };
        }

        if (string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) &&
            m.ToolCalls is { Count: > 0 })
        {
            return new OpenAiMessage
            {
                Role = "assistant",
                Content = string.IsNullOrEmpty(m.Content) ? null : m.Content,
                ToolCalls = m.ToolCalls.Select(tc => new OpenAiToolCall
                {
                    Id = tc.Id,
                    Type = "function",
                    Function = new OpenAiToolCallFunction
                    {
                        Name = tc.Name,
                        Arguments = tc.ArgumentsJson
                    }
                }).ToList()
            };
        }

        return new OpenAiMessage
        {
            Role = m.Role,
            Content = m.Content
        };
    }

    private sealed class OpenAiChatRequest
    {
        public string Model { get; set; } = string.Empty;
        public List<OpenAiMessage> Messages { get; set; } = [];
        public List<OpenAiTool>? Tools { get; set; }
        public string? ToolChoice { get; set; }
        public double Temperature { get; set; }
        public int MaxTokens { get; set; }
    }

    private sealed class OpenAiMessage
    {
        public string Role { get; set; } = string.Empty;
        public string? Content { get; set; }
        public string? ToolCallId { get; set; }
        public List<OpenAiToolCall>? ToolCalls { get; set; }
    }

    private sealed class OpenAiTool
    {
        public string Type { get; set; } = "function";
        public OpenAiToolFunction Function { get; set; } = new();
    }

    private sealed class OpenAiToolFunction
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public JsonElement Parameters { get; set; }
    }

    private sealed class OpenAiToolCall
    {
        public string? Id { get; set; }
        public string? Type { get; set; }
        public OpenAiToolCallFunction? Function { get; set; }
    }

    private sealed class OpenAiToolCallFunction
    {
        public string? Name { get; set; }
        public string? Arguments { get; set; }
    }

    private sealed class OpenAiChatResponse
    {
        public List<OpenAiChoice>? Choices { get; set; }
    }

    private sealed class OpenAiChoice
    {
        public OpenAiMessage? Message { get; set; }
    }
}
