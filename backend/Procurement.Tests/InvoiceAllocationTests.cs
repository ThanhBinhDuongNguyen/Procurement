using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class InvoiceAllocationTests
{
    [Fact]
    public async Task Accepted_receipt_quantity_cannot_be_reused_across_invoices()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", SupplierId = Guid.NewGuid(), WarehouseId = "WH", Currency = "VND", Status = OrderStatus.PartiallyReceived };
        var poLine = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, AcceptedQuantity = 96, UnitPriceMinor = 10 };
        order.Lines.Add(poLine);
        var receipt = new Receipt { LegalEntityId = "LE", GrnId = "GRN", QcId = "QC", PurchaseOrderId = order.Id, Status = ReceiptStatus.QcConfirmed };
        var grnLine = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = poLine.Id, CountedQuantity = 98, AcceptedQuantity = 96, RejectedQuantity = 2 };
        receipt.Lines.Add(grnLine); db.PurchaseOrders.Add(order); db.Receipts.Add(receipt);
        SupplierInvoice Invoice(string number, decimal qty)
        {
            var value = new SupplierInvoice { LegalEntityId = "LE", SupplierId = order.SupplierId, PurchaseOrderId = order.Id, InvoiceNumber = number, Currency = "VND", EvidenceReference = "invoice-proof" };
            value.Lines.Add(new SupplierInvoiceLine { SupplierInvoiceId = value.Id, PurchaseOrderLineId = poLine.Id, Quantity = qty, UnitPriceMinor = 10 }); return value;
        }
        var first = Invoice("INV1", 96); var second = Invoice("INV2", 1);
        db.SupplierInvoices.AddRange(first, second); await db.SaveChangesAsync();
        var api = new InvoicesController(db, new ApActor());
        Assert.IsType<OkObjectResult>(await api.Allocate(first.Id, new AllocationCommand(1, new[] { new AllocationLineCommand(grnLine.Id, first.Lines[0].Id, 96) })));
        Assert.IsType<ConflictObjectResult>(await api.Allocate(second.Id, new AllocationCommand(1, new[] { new AllocationLineCommand(grnLine.Id, second.Lines[0].Id, 1) })));
        Assert.Equal(1, await db.ReceiptInvoiceAllocations.CountAsync());
        Assert.Equal(1, second.Version);
        Assert.IsType<OkObjectResult>(await api.Preview(first.Id));
    }
    private sealed class ApActor : ICurrentActor
    {
        public string UserId => "ap";
        public IReadOnlySet<string> Roles => new HashSet<string> { "Ap" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
