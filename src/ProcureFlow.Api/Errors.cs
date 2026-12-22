using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Domain.Common;
using ProcureFlow.Infrastructure.Identity;

namespace ProcureFlow.Api;

public static class Errors
{
    public static Task WriteAsync(HttpContext context, int status, string code, string detail, IReadOnlyDictionary<string, string[]>? errors)
    {
        context.Response.StatusCode = status;
        var problem = new ProblemDetails
        {
            Status = status,
            Title = status switch
            {
                400 => "Invalid request",
                401 => "Not signed in",
                403 => "Not allowed",
                404 => "Not found",
                409 => "Conflict",
                422 => "Not possible",
                429 => "Too many requests",
                _ => "Something went wrong"
            },
            Type = $"https://httpstatuses.io/{status}",
            Detail = detail,
            Instance = context.Request.Path
        };
        problem.Extensions["code"] = code;
        problem.Extensions["correlationId"] = context.RequestServices.GetRequiredService<CurrentUser>().CorrelationId;
        if (errors is { Count: > 0 }) problem.Extensions["errors"] = errors;
        return context.Response.WriteAsJsonAsync(problem, options: null, "application/problem+json");
    }
}

public sealed class ExceptionHandler(ILogger<ExceptionHandler> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        switch (exception)
        {
            case AppException e:
                await Errors.WriteAsync(context, e.Kind switch
                {
                    ErrorKind.Validation => 400,
                    ErrorKind.Unauthorized => 401,
                    ErrorKind.Forbidden => 403,
                    ErrorKind.NotFound => 404,
                    ErrorKind.Conflict => 409,
                    _ => 422
                }, e.Code, e.Message, e.Errors);
                return true;
            case BadHttpRequestException e:
                await Errors.WriteAsync(context, e.StatusCode, "request.invalid",
                    e.StatusCode == 413 ? "The request is too large." : "The request could not be read. Check the submitted values.", null);
                return true;
            case DbUpdateConcurrencyException:
                var stale = Fail.Stale();
                await Errors.WriteAsync(context, 409, stale.Code, stale.Message, null);
                return true;
            case OperationCanceledException when context.RequestAborted.IsCancellationRequested:
                context.Response.StatusCode = 499;
                return true;
        }
        log.LogError(exception, "Unhandled error on {Method} {Path}", context.Request.Method, context.Request.Path);
        await Errors.WriteAsync(context, 500, "server_error", "An unexpected error occurred. Try again, and quote the correlation ID if it continues.", null);
        return true;
    }
}
