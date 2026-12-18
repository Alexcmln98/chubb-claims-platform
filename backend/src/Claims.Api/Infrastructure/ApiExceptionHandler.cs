using Claims.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Infrastructure;

/// <summary>Maps exceptions to RFC 7807 ProblemDetails so the frontend gets one consistent error shape.</summary>
public class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        var (status, title) = ex switch
        {
            DomainException => (StatusCodes.Status422UnprocessableEntity, ex.Message),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict,
                "This claim was just changed by someone else. Refresh and try again."),
            KeyNotFoundException => (StatusCodes.Status404NotFound, ex.Message),
            UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, "Not signed in."),
            _ => (StatusCodes.Status500InternalServerError, "Something went wrong."),
        };
        if (status == 500) logger.LogError(ex, "Unhandled exception");

        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status, Title = title, Instance = ctx.Request.Path,
            Extensions = { ["traceId"] = ctx.TraceIdentifier },
        }, ct);
        return true;   // "handled - don't pass it on"
    }
}