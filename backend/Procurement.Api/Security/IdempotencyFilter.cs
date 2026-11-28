using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Security;

public sealed class IdempotencyFilter(ProcurementDbContext db, IOptions<JsonOptions> jsonOptions) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!request.Path.StartsWithSegments("/api/procurement") || HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method)) { await next(); return; }
        var key = request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200) { context.Result = new BadRequestObjectResult(new { code = "IDEMPOTENCY_KEY_REQUIRED", correlationId = context.HttpContext.TraceIdentifier }); return; }
        var principal = context.HttpContext.User;
        var scope = Hash(JsonSerializer.SerializeToElement(new { actor = principal.Identity?.Name, claims = principal.Claims.Select(x => new { x.Type, x.Value }).OrderBy(x => x.Type).ThenBy(x => x.Value) }));
        var hash = Hash(JsonSerializer.SerializeToElement(new { method = request.Method, path = request.Path.Value, arguments = context.ActionArguments }, jsonOptions.Value.JsonSerializerOptions));
        await using var tx = await db.Database.BeginTransactionAsync();
        var existing = await db.IdempotencyRecords.SingleOrDefaultAsync(x => x.Scope == scope && x.Key == key);
        if (existing is not null)
        {
            if (existing.PayloadHash != hash) context.Result = new ConflictObjectResult(new { code = "IDEMPOTENCY_CONFLICT" });
            else
            {
                var replay = JsonSerializer.Deserialize<StoredResponse>(existing.ResponseJson)!;
                context.Result = new ContentResult { StatusCode = replay.StatusCode, ContentType = "application/json", Content = replay.Body };
            }
            return;
        }
        var executed = await next();
        if (executed.Exception is not null || executed.Canceled) return;
        var result = executed.Result;
        var status = result switch { ObjectResult value => value.StatusCode ?? 200, ContentResult value => value.StatusCode ?? 200, StatusCodeResult value => value.StatusCode, ForbidResult => 403, ChallengeResult => 401, _ => 200 };
        if (status >= 400) return;
        var body = result switch { ObjectResult value => JsonSerializer.Serialize(value.Value, jsonOptions.Value.JsonSerializerOptions), ContentResult value => value.Content ?? "null", StatusCodeResult => "null", _ => throw new InvalidOperationException("Unsupported idempotent command response.") };
        db.IdempotencyRecords.Add(new IdempotencyRecord { Scope = scope, Key = key, PayloadHash = hash, ResponseJson = JsonSerializer.Serialize(new StoredResponse(status, body)) });
        await db.SaveChangesAsync(); await tx.CommitAsync();
    }
    public static string Hash(JsonElement value)
    {
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) Write(writer, value);
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }
    private static void Write(Utf8JsonWriter writer, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object) { writer.WriteStartObject(); foreach (var item in value.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal)) { writer.WritePropertyName(item.Name); Write(writer, item.Value); } writer.WriteEndObject(); }
        else if (value.ValueKind == JsonValueKind.Array) { writer.WriteStartArray(); foreach (var item in value.EnumerateArray()) Write(writer, item); writer.WriteEndArray(); }
        else if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)) writer.WriteRawValue(number.ToString("G29", System.Globalization.CultureInfo.InvariantCulture));
        else value.WriteTo(writer);
    }
    private sealed record StoredResponse(int StatusCode, string Body);
}
