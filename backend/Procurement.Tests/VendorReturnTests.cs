using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class VendorReturnTests
{
    [Fact]
    public async Task Return_is_capped_by_original_QC_and_does_not_change_accepted_quantity()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", SupplierId = Guid.NewGuid(), WarehouseId = "WH", Currency = "VND", Status = OrderStatus.PartiallyReceived };
        var poLine = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, AcceptedQuantity = 96, RejectedQuantity = 2 };
        order.Lines.Add(poLine);
        var receipt = new Receipt { LegalEntityId = "LE", PurchaseOrderId = order.Id, GrnId = "GRN", QcId = "QC", Status = ReceiptStatus.QcConfirmed };
        var line = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = poLine.Id, CountedQuantity = 98, AcceptedQuantity = 96, RejectedQuantity = 2 };
        receipt.Lines.Add(line); db.PurchaseOrders.Add(order); db.Receipts.Add(receipt); await db.SaveChangesAsync();
        var api = new VendorClaimsController(db, new Buyer());
        Assert.IsType<OkObjectResult>(await api.CreateClaim(new ClaimCommand(poLine.Id, 1, "SHORT_QC", "qc-proof")));
        Assert.IsType<OkObjectResult>(await api.ProposeReturn(new ReturnCommand(line.Id, 2, 2, "DEFECT", "return-proof")));
        Assert.IsType<ConflictObjectResult>(await api.ProposeReturn(new ReturnCommand(line.Id, 2, 1, "DEFECT", "stale")));
        Assert.IsType<ConflictObjectResult>(await api.ProposeReturn(new ReturnCommand(line.Id, 3, 97, "DEFECT", "over")));
        Assert.Equal(1, await db.SupplierReturns.CountAsync());
        Assert.Equal(96m, poLine.AcceptedQuantity);
        Assert.Equal(4m, poLine.OrderedQuantity - poLine.AcceptedQuantity);
        Assert.Equal(3, order.Version);
    }
    private sealed class Buyer : ICurrentActor
    {
        public string UserId => "buyer";
        public IReadOnlySet<string> Roles => new HashSet<string> { "Buyer" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
