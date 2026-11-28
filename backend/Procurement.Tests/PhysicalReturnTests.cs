using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class PhysicalReturnTests
{
    [Fact]
    public async Task Accepted_return_reopens_obligation_and_requires_reallocation_and_fresh_Finance_evidence()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Open };
        var poLine = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, AcceptedQuantity = 100, UnitPriceMinor = 10 }; order.Lines.Add(poLine);
        var receipt = new Receipt { LegalEntityId = "LE", PurchaseOrderId = order.Id, GrnId = "GRN", QcId = "QC", Status = ReceiptStatus.QcConfirmed };
        var line = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = poLine.Id, CountedQuantity = 100, AcceptedQuantity = 100, EvidenceReference = "original" }; receipt.Lines.Add(line);
        var invoice = new SupplierInvoice { LegalEntityId = "LE", SupplierId = order.SupplierId, PurchaseOrderId = order.Id, InvoiceNumber = "INV", Currency = "VND", EvidenceReference = "invoice" };
        var invoiceLine = new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = poLine.Id, Quantity = 100, UnitPriceMinor = 10 }; invoice.Lines.Add(invoiceLine);
        db.PurchaseOrders.Add(order); db.Receipts.Add(receipt); db.SupplierInvoices.Add(invoice);
        db.ReceiptInvoiceAllocations.Add(new ReceiptInvoiceAllocation { ReceiptLineId = line.Id, SupplierInvoiceLineId = invoiceLine.Id, Quantity = 100 });
        db.FinanceMatchProjections.Add(new FinanceMatchProjection { LegalEntityId = "LE", MatchId = "MATCH", MatchVersion = 1, SupplierInvoiceId = invoice.Id, Status = "MATCHED", PayloadJson = "{}" }); await db.SaveChangesAsync();
        var actor = new Actor(); var claims = new VendorClaimsController(db, actor); var invoices = new InvoicesController(db, actor);
        Assert.IsType<OkObjectResult>(await claims.ProposeReturn(new ReturnCommand(line.Id, 1, 2, "DEFECT", "proposal")));
        var value = await db.SupplierReturns.SingleAsync();
        Assert.IsType<OkObjectResult>(await claims.CompleteReturn(value.Id, new ReturnCompletion(1, 2, 2, 0, "carrier handover")));
        Assert.Equal(2m, poLine.OpenQuantity); Assert.Equal(100m, poLine.AcceptedQuantity); Assert.Equal(98m, poLine.NetAcceptedQuantity); Assert.Equal(98m, line.EligibleAcceptedQuantity);
        Assert.IsType<ConflictObjectResult>(await claims.CompleteReturn(value.Id, new ReturnCompletion(2, 3, 2, 0, "retry")));
        async Task<JsonElement> Preview() => JsonSerializer.SerializeToElement(((OkObjectResult)await invoices.Preview(invoice.Id)).Value);
        Assert.Equal("HOLD", (await Preview()).GetProperty("status").GetString());
        var qc = new ReceiptsController(db, actor);
        Assert.IsType<OkObjectResult>(await qc.Confirm(new QcCommand("LE", "REPLACEMENT", "REPLACEMENT-QC", order.Id, new[] { new QcLine(poLine.Id, 2, 2, 0, "replacement QC") })));
        Assert.Equal(102m, poLine.AcceptedQuantity); Assert.Equal(100m, poLine.NetAcceptedQuantity); Assert.Equal(0m, poLine.OpenQuantity);
        var replacement = await db.ReceiptLines.SingleAsync(x => x.ReceiptId != receipt.Id);
        Assert.IsType<OkObjectResult>(await invoices.Reallocate(invoice.Id, new ReallocationCommand(1, "Replace returned QC evidence", "physical return", new[] { new AllocationLineCommand(line.Id, invoiceLine.Id, 98), new AllocationLineCommand(replacement.Id, invoiceLine.Id, 2) })));
        Assert.Equal("MATCHED", (await Preview()).GetProperty("status").GetString());
        var exception = await db.ExceptionCases.SingleAsync(); Assert.Equal(ExceptionStatus.WaitingExternal, exception.Status);
        exception.Status = ExceptionStatus.Closed; await db.SaveChangesAsync();
        var orders = new OrdersController(db, actor);
        Assert.IsType<ConflictObjectResult>(await orders.Close(order.Id, new CloseOrderCommand(order.Version, "settle", "evidence")));
        db.FinanceMatchProjections.Add(new FinanceMatchProjection { LegalEntityId = "LE", MatchId = "MATCH", MatchVersion = 2, SupplierInvoiceId = invoice.Id, Status = "MATCHED", PayloadJson = "{}" }); await db.SaveChangesAsync();
        Assert.IsType<OkObjectResult>(await orders.Close(order.Id, new CloseOrderCommand(order.Version, "settled with fresh match", "evidence")));
        Assert.Contains(await db.AuditEvents.ToListAsync(), x => x.Action == "InvoiceReallocated" && x.Detail.Contains("previous"));
    }
    private sealed class Actor : ICurrentActor
    {
        public string UserId => "operator";
        public IReadOnlySet<string> Roles => new HashSet<string> { "Buyer", "WarehouseQc", "Ap" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
