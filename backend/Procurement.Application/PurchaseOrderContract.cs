using System.Globalization;
using System.Text.Json;
using Procurement.Domain;

namespace Procurement.Application;

public static class PurchaseOrderContract
{
    public static string Serialize(PurchaseOrder order, string vendorId, string correlationId, DateTimeOffset now)
    {
        var timestamp = now.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        return JsonSerializer.Serialize(new
        {
            messageId = Guid.NewGuid().ToString(), contractId = "H01", schemaVersion = 2,
            kind = "COMMAND", source = "PROC", target = "WMS", legalEntityId = order.LegalEntityId,
            correlationId, occurredAt = timestamp, recordedAt = timestamp,
            idempotencyKey = $"{order.Code}:{order.Version}:{order.WarehouseId}",
            data = new
            {
                poId = order.Code, poVersion = order.Version, legalEntityId = order.LegalEntityId,
                vendorId, warehouseId = order.WarehouseId,
                lines = order.Lines.Select(line => new
                {
                    poLineId = line.Id.ToString(), skuId = line.SkuId, uom = line.Uom,
                    qty = line.OrderedQuantity.ToString("0.############################", CultureInfo.InvariantCulture),
                    serialRequired = line.SerialRequired
                })
            }
        });
    }
}
