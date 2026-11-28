using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ReceiptDefectTests
{
    [Theory]
    [InlineData("Quarantine")]
    [InlineData("ReturnToSupplier")]
    public async Task Closing_requires_defect_reason_and_physical_disposition_evidence(string disposition)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Open };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 2, AcceptedQuantity = 2, RejectedQuantity = 1, UnitPriceMinor = 10 }; order.Lines.Add(line); db.PurchaseOrders.Add(order);
        var receipt = new Receipt { LegalEntityId = "LE", GrnId = "GRN", QcId = "QC", PurchaseOrderId = order.Id, Status = ReceiptStatus.QcConfirmed };
        var receiptLine = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = line.Id, CountedQuantity = 3, AcceptedQuantity = 2, RejectedQuantity = 1, EvidenceReference = "QC photos" }; receipt.Lines.Add(receiptLine); db.Receipts.Add(receipt);
        var invoice = new SupplierInvoice { LegalEntityId = "LE", PurchaseOrderId = order.Id, InvoiceNumber = "INV", Currency = "VND", EvidenceReference = "scan" }; invoice.Lines.Add(new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = line.Id, Quantity = 2, UnitPriceMinor = 10 }); db.SupplierInvoices.Add(invoice);
        db.FinanceMatchProjections.Add(new FinanceMatchProjection { LegalEntityId = "LE", MatchId = "M", MatchVersion = 1, SupplierInvoiceId = invoice.Id, Status = "MATCHED", PayloadJson = "{}" }); await db.SaveChangesAsync();
        var actor = new Actor(); var orders = new OrdersController(db, actor); var defects = new ReceiptDefectsController(db, actor);
        Assert.IsType<ConflictObjectResult>(await orders.Close(order.Id, new CloseOrderCommand(order.Version, "complete", "review")));
        var command = new DefectDispositionCommand(order.Version, receiptLine.Id, "DAMAGED", disposition, "photos and quarantine/handover instruction");
        Assert.IsType<BadRequestObjectResult>(await defects.Record(receipt.Id, command with { ReasonCode = "" }));
        Assert.IsType<BadRequestObjectResult>(await defects.Record(receipt.Id, command with { EvidenceReference = "" }));
        Assert.IsType<BadRequestObjectResult>(await defects.Record(receipt.Id, command with { Disposition = "StockAdjusted" }));
        Assert.IsType<OkObjectResult>(await defects.Record(receipt.Id, command));
        Assert.IsType<ConflictObjectResult>(await defects.Record(receipt.Id, command with { ExpectedOrderVersion = order.Version }));
        Assert.Equal(2m, line.AcceptedQuantity); Assert.Equal(1m, line.RejectedQuantity); Assert.Equal(3m, receiptLine.CountedQuantity);
        if (disposition == "ReturnToSupplier")
        {
            Assert.IsType<ConflictObjectResult>(await orders.Close(order.Id, new CloseOrderCommand(order.Version, "still awaiting handover", "review")));
            var claims = new VendorClaimsController(db, actor);
            Assert.IsType<OkObjectResult>(await claims.ProposeReturn(new ReturnCommand(receiptLine.Id, order.Version, 1, "DAMAGED", "return instruction")));
            var returned = await db.SupplierReturns.SingleAsync();
            Assert.IsType<OkObjectResult>(await claims.CompleteReturn(returned.Id, new ReturnCompletion(returned.Version, order.Version, 0, 1, "actual carrier handover")));
        }
        Assert.IsType<OkObjectResult>(await orders.Close(order.Id, new CloseOrderCommand(order.Version, "resolved", "review")));
        var proof = await db.ReceiptDefectDispositions.SingleAsync(); Assert.Equal(1m, proof.RejectedQuantity); Assert.Equal(disposition, proof.Disposition);
        db.Entry(proof).Property(x => x.EvidenceReference).CurrentValue = "overwrite"; await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
    private sealed class Actor : ICurrentActor
    {
        public string UserId => "qc";
        public IReadOnlySet<string> Roles => new HashSet<string> { "WarehouseQc", "Buyer" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string entity) { if (!LegalEntities.Contains(entity)) throw new UnauthorizedAccessException(); }
    }
}
