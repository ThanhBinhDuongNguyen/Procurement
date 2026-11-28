using System.Globalization;
using System.Text.Json;
using Procurement.Application;
using Procurement.Domain;

namespace Procurement.Tests;

public sealed class PurchaseOrderContractTests
{
    [Theory]
    [InlineData("vi-VN")]
    [InlineData("en-US")]
    public void H01_has_envelope_and_decimal_wire_values_without_price(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            var order = new PurchaseOrder { LegalEntityId = "LE-01", Code = "PO-1042", SupplierId = Guid.NewGuid(), WarehouseId = "WH-01", Currency = "VND", Version = 2 };
            order.Lines.Add(new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU-01", Uom = "KG", OrderedQuantity = 1.25m, UnitPriceMinor = 10000 });
            using var json = JsonDocument.Parse(PurchaseOrderContract.Serialize(order, "SUP-01", "correlation-01", new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(7))));
            var root = json.RootElement;
            Assert.Equal("COMMAND", root.GetProperty("kind").GetString());
            Assert.Equal(2, root.GetProperty("schemaVersion").GetInt32());
            Assert.EndsWith("Z", root.GetProperty("occurredAt").GetString());
            Assert.Equal("correlation-01", root.GetProperty("correlationId").GetString());
            var data = root.GetProperty("data");
            Assert.Equal(root.GetProperty("legalEntityId").GetString(), data.GetProperty("legalEntityId").GetString());
            Assert.Equal("SUP-01", data.GetProperty("vendorId").GetString());
            Assert.Equal("WH-01", data.GetProperty("warehouseId").GetString());
            var line = data.GetProperty("lines")[0];
            Assert.Equal("1.25", line.GetProperty("qty").GetString());
            Assert.False(line.TryGetProperty("unitPriceMinor", out _));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }
}
