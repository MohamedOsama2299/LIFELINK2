using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using LifeLink.Core.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;

namespace LifeLink.API.Middleware;

/// <summary>
/// Centralized modern .NET 10 global exception handler implementing IExceptionHandler.
/// Intercepts unhandled exceptions, maps them to standard RFC 7807 ProblemDetails responses,
/// and prevents sensitive internal implementation details from leaking in Production.
/// </summary>
public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted)
        {
            logger.LogWarning("Response has already started; GlobalExceptionHandler cannot modify the response.");
            return false;
        }

        var (statusCode, title, defaultDetail) = MapException(exception);

        // Security logging: Log warning for client/domain errors, error for unhandled server failures
        if (statusCode >= 500)
        {
            logger.LogError(
                exception,
                "Unhandled server exception occurred: {Message} | TraceId: {TraceId} | Path: {Path}",
                exception.Message,
                httpContext.TraceIdentifier,
                httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning(
                "Client/Domain exception ({StatusCode}): {Message} | Path: {Path}",
                statusCode,
                exception.Message,
                httpContext.Request.Path);
        }

        var isDev = environment.IsDevelopment();
        var isExplicitDomainException = exception is BadRequestException
                                                or ValidationException
                                                or NotFoundException
                                                or ConflictException
                                                or ForbiddenException
                                                or UnauthorizedException
                                                or UnauthorizedAccessException
                                                or SecurityTokenException
                                                or InvalidOperationException
                                                or ArgumentException;

        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = isDev || isExplicitDomainException ? exception.Message : defaultDetail,
            Instance = httpContext.Request.Path,
            Type = GetRfcTypeUri(statusCode)
        };

        // Attach standardized extension properties
        problemDetails.Extensions["timestamp"] = DateTime.UtcNow;
        problemDetails.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        // In Development, include exception details and stack trace
        if (isDev)
        {
            problemDetails.Extensions["exceptionType"] = exception.GetType().FullName;
            problemDetails.Extensions["stackTrace"] = exception.StackTrace;
        }

        // Attach structured validation errors if ValidationException
        if (exception is ValidationException validationException && validationException.Errors.Count > 0)
        {
            problemDetails.Extensions["errors"] = validationException.Errors;
        }

        httpContext.Response.StatusCode = statusCode;
        httpContext.Response.ContentType = "application/problem+json";

        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);

        return true;
    }

    private static (int StatusCode, string Title, string DefaultDetail) MapException(Exception exception)
    {
        return exception switch
        {
            DbUpdateConcurrencyException or ConflictException => (
                StatusCodes.Status409Conflict,
                "Conflict",
                "The resource was modified or updated concurrently by another operation. Please refresh and try again."
            ),

            NotFoundException or KeyNotFoundException => (
                StatusCodes.Status404NotFound,
                "Resource Not Found",
                "The requested resource was not found on the server."
            ),

            ValidationException => (
                StatusCodes.Status400BadRequest,
                "Validation Error",
                "One or more validation errors occurred."
            ),

            BadRequestException or InvalidOperationException or ArgumentException => (
                StatusCodes.Status400BadRequest,
                "Bad Request",
                "The request cannot be processed due to invalid parameters or business state."
            ),

            UnauthorizedException or UnauthorizedAccessException or SecurityTokenException => (
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "Authentication is required or has failed."
            ),

            ForbiddenException => (
                StatusCodes.Status403Forbidden,
                "Forbidden",
                "You do not have permission to access this resource."
            ),

            TimeoutException or OperationCanceledException => (
                StatusCodes.Status408RequestTimeout,
                "Request Timeout",
                "The operation timed out or was canceled."
            ),

            _ => (
                StatusCodes.Status500InternalServerError,
                "Internal Server Error",
                "An unexpected internal error occurred. Please contact system support."
            )
        };
    }

    private static string GetRfcTypeUri(int statusCode) => statusCode switch
    {
        400 => "https://tools.ietf.org/html/rfc7231#section-6.5.1",
        401 => "https://tools.ietf.org/html/rfc7235#section-3.1",
        403 => "https://tools.ietf.org/html/rfc7231#section-6.5.3",
        404 => "https://tools.ietf.org/html/rfc7231#section-6.5.4",
        408 => "https://tools.ietf.org/html/rfc7231#section-6.5.7",
        409 => "https://tools.ietf.org/html/rfc7231#section-6.5.8",
        _   => "https://tools.ietf.org/html/rfc7231#section-6.6.1"
    };
}
