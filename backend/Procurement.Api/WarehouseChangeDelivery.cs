using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api;

internal sealed class WarehouseChangeDelivery(ProcurementDbContext db, HttpClient http)
{
    public async Task DeliverOneAsync(Uri endpoint, string token, string[] entities, string warehouse, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var inWarehouse = db.OutboxMessages.FromSqlInterpolated($"""
            SELECT * FROM OutboxMessages
            WHERE CASE WHEN json_valid(PayloadJson) THEN json_extract(PayloadJson, '$.change.warehouseId') END = {warehouse}
            """).Select(x => x.Id);
        var ready = db.OutboxMessages.Where(x => x.ContractId == ConnectedPurchaseOrders.ContractId && entities.Contains(x.LegalEntityId) &&
            inWarehouse.Contains(x.Id) && (x.DeliveryStatus == "Preparing" || x.DeliveryStatus == "CommitPending" || x.DeliveryStatus == "AbortPending") &&
            x.NextAttemptTicks <= now.UtcTicks && x.LeaseUntilTicks <= now.UtcTicks);
        var pendingId = await ready.OrderBy(x => x.NextAttemptTicks).ThenBy(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (pendingId is not Guid id) return;
        var lease = now.AddMinutes(1).UtcTicks;
        if (await ready.Where(x => x.Id == id).ExecuteUpdateAsync(set => set.SetProperty(x => x.LeaseUntilTicks, lease)
            .SetProperty(x => x.Attempts, x => x.Attempts + 1).SetProperty(x => x.Version, x => x.Version + 1), ct) == 0) return;

        var snapshot = await db.OutboxMessages.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        var approval = JsonSerializer.Deserialize<WarehousePurchaseApproval>(snapshot.PayloadJson, ConnectedPurchaseOrders.Json)!;
        var phase = snapshot.DeliveryStatus switch { "Preparing" => "prepare", "CommitPending" => "commit", _ => "abort" };
        var result = await SendAsync(endpoint, token, phase, approval.Change, ct);

        if (result.Retry)
        {
            var nextAttempt = DateTimeOffset.UtcNow.AddSeconds(Math.Min(300, Math.Pow(2, snapshot.Attempts))).UtcTicks;
            await db.OutboxMessages.Where(x => x.Id == id && x.LeaseUntilTicks == lease).ExecuteUpdateAsync(set =>
                set.SetProperty(x => x.LastErrorCode, result.Reason)
                    .SetProperty(x => x.NextAttemptTicks, nextAttempt)
                    .SetProperty(x => x.LeaseUntilTicks, 0L).SetProperty(x => x.Version, x => x.Version + 1), ct);
            return;
        }

        if (phase == "prepare" && result.Reason is null)
        {
            if (await ApplyLocallyAsync(id, lease, approval, ct) is { } error)
                await UpdatePhaseAsync(id, lease, approval, "AbortPending", error, ct);
            return;
        }
        var status = phase == "commit" ? "Acknowledged" : "Rejected";
        await UpdatePhaseAsync(id, lease, approval, status, result.Reason ?? snapshot.LastErrorCode, ct);
    }

    private async Task<string?> ApplyLocallyAsync(Guid id, long lease, WarehousePurchaseApproval approval, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var message = await db.OutboxMessages.SingleOrDefaultAsync(x => x.Id == id && x.LeaseUntilTicks == lease, ct);
        if (message is null) return null;
        IActionResult? result;
        try
        {
            result = approval.Change.Kind == "amend"
                ? await new OrderAmendmentsController(db, approval.Actor).ApplyWarehouseApprovalAsync(approval)
                : await new OrderCancellationsController(db, approval.Actor).ApplyWarehouseApprovalAsync(approval);
        }
        catch (UnauthorizedAccessException) { result = null; }
        if (result is OkObjectResult)
        {
            SetPhase(message, "CommitPending", null);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return null;
        }

        await tx.RollbackAsync(ct);
        db.ChangeTracker.Clear();
        return result is ObjectResult { Value: { } problem } &&
            JsonSerializer.SerializeToElement(problem).TryGetProperty("code", out var code)
            ? code.GetString() ?? "PROCUREMENT_REVIEW_CHANGED" : "PROCUREMENT_REVIEW_CHANGED";
    }

    private async Task UpdatePhaseAsync(Guid id, long lease, WarehousePurchaseApproval approval, string status,
        string? reason, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var message = await db.OutboxMessages.SingleOrDefaultAsync(x => x.Id == id && x.LeaseUntilTicks == lease, ct);
        if (message is null) return;
        SetPhase(message, status, reason);
        if (status is "Acknowledged" or "Rejected")
        {
            var reviewStatus = status == "Acknowledged" ? "Approved" : "WarehouseRejected";
            if (approval.Change.Kind == "amend")
            {
                var review = await db.OrderAmendments.SingleAsync(x => x.Id == approval.Change.Id, ct);
                review.Status = reviewStatus; review.Version++;
            }
            else
            {
                var review = await db.OrderCancellations.SingleAsync(x => x.Id == approval.Change.Id, ct);
                review.Status = reviewStatus; review.Version++;
            }
            db.AuditEvents.Add(new AuditEvent
            {
                LegalEntityId = approval.Change.LegalEntityId, Actor = approval.Actor.UserId,
                Action = "WmsPurchaseOrderChange" + reviewStatus, AggregateId = approval.Change.Id.ToString(),
                Detail = reason ?? approval.Change.PoId
            });
            message.PublishedAtUtc = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static void SetPhase(OutboxMessage message, string status, string? reason)
    {
        message.DeliveryStatus = status;
        message.LastErrorCode = reason;
        message.NextAttemptTicks = 0;
        message.LeaseUntilTicks = 0;
        message.Attempts = 0;
        message.Version++;
    }

    private async Task<(bool Retry, string? Reason)> SendAsync(Uri endpoint, string token, string phase,
        WarehousePurchaseChange change, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(new { phase, change })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return (true, "HTTP_" + (int)response.StatusCode);
            using var ack = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = ack.RootElement;
            if (root.GetProperty("id").GetGuid() != change.Id || root.GetProperty("phase").GetString() != phase)
                return (true, "ACK_INVALID");
            var outcome = root.GetProperty("outcome").GetString();
            if (outcome == "ACCEPTED") return (false, null);
            if (phase == "prepare" && outcome == "REJECTED" && root.GetProperty("reason").GetString() is { Length: <= 100 } reason)
                return (false, reason);
            return (true, "ACK_INVALID");
        }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            (error is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException))
        {
            return (true, "DELIVERY_UNKNOWN");
        }
    }
}
