using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Procurement.Api.Security;

public sealed class RestProblemFilter : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (!context.HttpContext.Request.Path.StartsWithSegments("/api")) return;
        var status = context.Result switch { ObjectResult r => r.StatusCode ?? 200, StatusCodeResult r => r.StatusCode, ForbidResult => 403, ChallengeResult => 401, _ => 200 };
        if (status < 400) return;
        var value = (context.Result as ObjectResult)?.Value;
        var problem = value as ProblemDetails ?? new ProblemDetails { Status = status };
        var fallback = Code(status);
        var code = problem.Extensions.TryGetValue("code", out var existing) ? existing?.ToString() : null;
        if (code is null && value is not null && value is not ProblemDetails)
        {
            var json = JsonSerializer.SerializeToElement(value);
            if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("code", out var field)) code = field.GetString();
        }
        code ??= problem.Title is not null && System.Text.RegularExpressions.Regex.IsMatch(problem.Title, "^[A-Z][A-Z0-9_]+$") ? problem.Title : fallback;
        problem.Status = status; problem.Title ??= code;
        problem.Extensions["code"] = code; problem.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
        context.Result = new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }
    public void OnResultExecuted(ResultExecutedContext context) { }
    public static string Code(int status) => status switch { 400 => "VALIDATION_ERROR", 401 => "AUTHENTICATION_REQUIRED", 403 => "PERMISSION_DENIED", 404 => "RESOURCE_NOT_FOUND", 409 => "STATE_CONFLICT", 422 => "BUSINESS_HOLD", _ => "REQUEST_FAILED" };
}
