using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using OrderManagement.Application.Abstractions;

namespace OrderManagement.Api.Infrastructure;

/// <summary>
/// Last line of defence: unexpected exceptions are logged with full details but the client only
/// receives a generic problem details body with a trace id (no stack traces or internal messages).
/// </summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title, detail, code) = exception switch
        {
            ConcurrencyConflictException => (
                StatusCodes.Status409Conflict,
                "Conflict",
                "The resource was modified by another request. Please retry.",
                "request.concurrency_conflict"),
            BadHttpRequestException badRequest => (
                badRequest.StatusCode,
                "Bad request",
                "The request is malformed.",
                "request.malformed"),
            OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested => (
                499,
                "Client closed request",
                "The request was cancelled by the client.",
                "request.cancelled"),
            _ => (
                StatusCodes.Status500InternalServerError,
                "An unexpected error occurred",
                "Please try again later. If the problem persists, contact support with the traceId.",
                "server.error"),
        };

        if (status >= 500)
        {
            logger.LogError(exception, "Unhandled exception processing {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning(exception, "Request failed with status {Status}", status);
        }

        httpContext.Response.StatusCode = status;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = detail,
                Type = $"https://httpstatuses.io/{status}",
                Extensions = { ["code"] = code },
            },
        });
    }
}
