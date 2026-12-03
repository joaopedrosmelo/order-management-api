using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using OrderManagement.Domain.Common;

namespace OrderManagement.Api.Infrastructure;

/// <summary>Maps expected business failures to RFC 9457 problem details responses.</summary>
public static class ProblemResults
{
    public static ObjectResult ToProblem(this Error error, HttpContext httpContext)
    {
        var status = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Unprocessable => StatusCodes.Status422UnprocessableEntity,
            _ => StatusCodes.Status500InternalServerError,
        };

        ProblemDetails problem = error is { Type: ErrorType.Validation, Details: not null }
            ? new ValidationProblemDetails(error.Details.ToDictionary(kv => kv.Key, kv => kv.Value))
            : new ProblemDetails();

        problem.Status = status;
        problem.Title = error.Type switch
        {
            ErrorType.Validation => "Validation failed",
            ErrorType.NotFound => "Resource not found",
            ErrorType.Conflict => "Conflict",
            ErrorType.Unprocessable => "Request cannot be processed",
            _ => "Error",
        };
        problem.Detail = error.Message;
        problem.Type = $"https://httpstatuses.io/{status}";
        problem.Instance = httpContext.Request.Path;
        problem.Extensions["code"] = error.Code;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;
        if (error.Details is not null && problem is not ValidationProblemDetails)
        {
            problem.Extensions["errors"] = error.Details;
        }

        return new ObjectResult(problem)
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" },
        };
    }
}
