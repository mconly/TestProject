using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using TestProject.Services;

namespace TestProject.Middleware;

/// <summary>Maps domain filesystem exceptions to RFC 7807 ProblemDetails responses.</summary>
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var (statusCode, title, detail) = exception switch
        {
            InvalidPathException ex => (StatusCodes.Status400BadRequest, "Invalid Path", ex.Message),
            PathAccessDeniedException ex => (StatusCodes.Status403Forbidden, "Access Denied", ex.Message),
            PathNotFoundException ex => (StatusCodes.Status404NotFound, "Not Found", ex.Message),
            PathAlreadyExistsException ex => (StatusCodes.Status409Conflict, "Conflict", ex.Message),
            PayloadTooLargeException ex => (StatusCodes.Status413PayloadTooLarge, "Payload Too Large", ex.Message),
            UnauthorizedAccessException => (StatusCodes.Status403Forbidden, "Access Denied", "The server does not have permission to access the requested item."),
            IOException => (StatusCodes.Status409Conflict, "File Operation Failed", "The requested file system operation could not be completed."),
            _ => (0, (string?)null, (string?)null)
        };

        if (statusCode == 0)
        {
            return false;
        }

        logger.LogWarning(exception, "Handled file browser API exception ({StatusCode}): {Title}", statusCode, title);

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        }, cancellationToken);

        return true;
    }
}
