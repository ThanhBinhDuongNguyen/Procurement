using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Procurement.Api.Security;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken cancellationToken)
    {
        var (status, code) = error switch
        {
            UnauthorizedAccessException => (403, "SCOPE_OR_PERMISSION_DENIED"),
            DbUpdateConcurrencyException => (409, "VERSION_CONFLICT"),
            DbUpdateException => (409, "DATA_CONFLICT"),
            ArgumentException => (400, "VALIDATION_ERROR"),
            _ => (500, "INTERNAL_ERROR")
        };
        logger.LogError(error, "Unhandled API exception {ErrorCode} for correlation {CorrelationId}", code, context.TraceIdentifier);
        context.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = code, Detail = status == 500 ? "Không thể xử lý yêu cầu." : "Yêu cầu không hợp lệ hoặc xung đột với dữ liệu hiện tại." };
        problem.Extensions["code"] = code;
        problem.Extensions["correlationId"] = context.TraceIdentifier;
        await context.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }
}
