using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Procurement.Domain;

namespace Procurement.Infrastructure;

public sealed record DrainMessage(Guid Id, string BusinessKey, string DeliveryStatus, int Version, string? Reason);
public sealed record DrainSnapshot(string LegalEntityId, string WarehouseId, DateTimeOffset CheckedAtUtc, bool Ready, IReadOnlyList<DrainMessage> Messages);

public static class SourceDrain
{
    public static async Task<DrainSnapshot> InspectAsync(ProcurementDbContext db, SourceAuthority authority)
    {
        var messages = await db.OutboxMessages.AsNoTracking().Where(x => x.ContractId == "H01" && x.LegalEntityId == authority.LegalEntityId).OrderBy(x => x.Id).ToListAsync();
        var relevant = new List<DrainMessage>(); var now = DateTimeOffset.UtcNow;
        foreach (var message in messages)
        {
            string? warehouse = null;
            try
            {
                using var payload = JsonDocument.Parse(message.PayloadJson);
                if (payload.RootElement.TryGetProperty("data", out var data) && data.TryGetProperty("warehouseId", out var value) && value.ValueKind == JsonValueKind.String) warehouse = value.GetString();
            }
            catch (JsonException) { }
            if (!string.IsNullOrWhiteSpace(warehouse) && warehouse != authority.WarehouseId) continue;
            var reason = string.IsNullOrWhiteSpace(warehouse) ? "OUTBOX_SCOPE_UNVERIFIED" : message.LeaseUntilTicks > now.UtcTicks ? "OUTBOX_LEASE_ACTIVE" : message.DeliveryStatus == "Acknowledged" && !string.IsNullOrWhiteSpace(message.AcknowledgementJson) ? null : message.DeliveryStatus == "Cancelled" && message.Attempts == 0 ? null : "OUTBOX_NOT_DRAINED";
            relevant.Add(new DrainMessage(message.Id, message.BusinessKey, message.DeliveryStatus, message.Version, reason));
        }
        return new DrainSnapshot(authority.LegalEntityId, authority.WarehouseId, now, relevant.All(x => x.Reason is null), relevant);
    }
}
