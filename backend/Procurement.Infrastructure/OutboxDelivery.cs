using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Procurement.Infrastructure;

public sealed class OutboxDelivery(ProcurementDbContext db, HttpClient client)
{
    public async Task<bool> DeliverOneAsync(Uri endpoint, string token, string[] allowedEntities,
        CancellationToken cancellationToken, string? connectedWarehouse = null)
    {
        if (string.IsNullOrWhiteSpace(token) || allowedEntities.Length == 0) return false;
        var now = DateTimeOffset.UtcNow;
        var ticks = now.UtcTicks;
        var candidates = db.OutboxMessages.Where(x => x.ContractId == "H01" && allowedEntities.Contains(x.LegalEntityId) &&
            (x.DeliveryStatus == "Pending" || x.DeliveryStatus == "Retry") && x.NextAttemptTicks <= ticks && x.LeaseUntilTicks <= ticks);
        if (!string.IsNullOrWhiteSpace(connectedWarehouse))
        {
            // The warehouse is stored in the immutable H01 envelope, including on older outbox rows.
            var inWarehouse = db.OutboxMessages.FromSqlInterpolated($"""
                SELECT * FROM OutboxMessages
                WHERE CASE WHEN json_valid(PayloadJson) THEN json_extract(PayloadJson, '$.data.warehouseId') END = {connectedWarehouse}
                """).Select(item => item.Id);
            candidates = candidates.Where(x => inWarehouse.Contains(x.Id) && db.SourceAuthorities.Any(authority =>
                authority.LegalEntityId == x.LegalEntityId && authority.WarehouseId == connectedWarehouse &&
                authority.Mode == "Connected" && authority.Writer == "WMS" && !authority.Frozen));
        }
        var id = await candidates.OrderBy(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(cancellationToken);
        if (id is null) return false;
        var leased = await candidates.Where(x => x.Id == id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.LeaseUntilTicks, now.AddMinutes(1).UtcTicks).SetProperty(x => x.Attempts, x => x.Attempts + 1).SetProperty(x => x.Version, x => x.Version + 1), cancellationToken);
        if (leased == 0) return false;
        var message = await db.OutboxMessages.SingleAsync(x => x.Id == id, cancellationToken);
        string? error = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(message.PayloadJson, Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("Idempotency-Key", message.BusinessKey);
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) error = "HTTP_" + (int)response.StatusCode;
            else
            {
                var raw = await response.Content.ReadAsStringAsync(cancellationToken);
                using var ack = JsonDocument.Parse(raw);
                using var sent = JsonDocument.Parse(message.PayloadJson);
                var root = ack.RootElement;
                var allowed = new[] { "messageId", "contractId", "schemaVersion", "correlationId", "processedAt", "outcome", "errorCode", "data" };
                var outcome = root.GetProperty("outcome").GetString();
                var field = outcome == "ACCEPTED" ? "receivingPlanId" : "reasonCode";
                var data = root.GetProperty("data");
                var valid = root.EnumerateObject().All(x => allowed.Contains(x.Name)) && !string.IsNullOrWhiteSpace(root.GetProperty("messageId").GetString())
                    && root.GetProperty("contractId").GetString() == "H01" && root.GetProperty("schemaVersion").GetInt32() == 2
                    && root.GetProperty("correlationId").GetString() == sent.RootElement.GetProperty("correlationId").GetString()
                    && root.GetProperty("processedAt").GetString() is { } timestamp && timestamp.EndsWith('Z') && DateTimeOffset.TryParse(timestamp, out _)
                    && (outcome == "ACCEPTED" || outcome == "REJECTED") && data.EnumerateObject().Count() == 1 && !string.IsNullOrWhiteSpace(data.GetProperty(field).GetString());
                if (!valid) error = "ACK_INVALID";
                else
                {
                    message.AcknowledgementJson = raw;
                    message.DeliveryStatus = outcome == "ACCEPTED" ? "Acknowledged" : "Rejected";
                    message.PublishedAtUtc = DateTimeOffset.UtcNow;
                }
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        { error = exception is HttpRequestException or TaskCanceledException ? "DELIVERY_UNKNOWN" : "ACK_INVALID"; }
        if (error is not null)
        {
            message.DeliveryStatus = message.Attempts >= 8 ? "DeadLetter" : "Retry";
            message.NextAttemptTicks = DateTimeOffset.UtcNow.AddSeconds(Math.Min(300, Math.Pow(2, message.Attempts))).UtcTicks;
        }
        message.LastErrorCode = error; message.LeaseUntilTicks = 0; message.Version++;
        await db.SaveChangesAsync(CancellationToken.None);
        return true;
    }
}
