using LifeLink.API.Extensions;
using LifeLink.Core.DTOs;
using LifeLink.Core.Exceptions;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LifeLink.API.Controllers;

/// <summary>
/// AI Health Assistant chat endpoints for answering donor questions, checking eligibility,
/// blood compatibility, and locating nearby hospitals with stock.
/// </summary>
[Authorize]
[ApiController]
[Route("api/ai-chat")]
public class AiChatController(IAiChatService aiChatService) : ControllerBase
{
    /// <summary>
    /// Sends a user message to the AI Health Assistant and returns the assistant's reply.
    /// </summary>
    /// <param name="dto">Chat message payload and optional device coordinates.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("message")]
    [EnableRateLimiting("ai-chat-limiter")]
    [ProducesResponseType(typeof(SendAiChatMessageResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<SendAiChatMessageResultDto>> SendMessage(
        [FromBody] SendAiChatMessageDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        try
        {
            var result = await aiChatService.SendMessageAsync(currentUserId.Value, dto, ct);
            return Ok(result);
        }
        catch (AiProviderException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Retrieves chat history for the specified conversation or the caller's most recent conversation.
    /// </summary>
    /// <param name="conversationId">Optional conversation identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("history")]
    [ProducesResponseType(typeof(AiChatHistoryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AiChatHistoryDto>> GetHistory(
        [FromQuery] int? conversationId = null,
        CancellationToken ct = default)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var history = await aiChatService.GetHistoryAsync(currentUserId.Value, conversationId, ct);
        return Ok(history);
    }

    /// <summary>
    /// Soft-deletes the specified conversation or all conversations belonging to the caller.
    /// </summary>
    /// <param name="conversationId">Optional conversation identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpDelete("history")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ClearHistory(
        [FromQuery] int? conversationId = null,
        CancellationToken ct = default)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        await aiChatService.ClearHistoryAsync(currentUserId.Value, conversationId, ct);
        return NoContent();
    }

    /// <summary>
    /// Returns the starter suggested questions for the AI Health Assistant empty state.
    /// </summary>
    [HttpGet("suggested-questions")]
    [ProducesResponseType(typeof(AiChatSuggestionsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<AiChatSuggestionsDto> GetSuggestedQuestions()
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        return Ok(new AiChatSuggestionsDto(aiChatService.GetSuggestedQuestions()));
    }
}
