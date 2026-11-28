using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class OrderClosureTests
{
    [Fact]
    public async Task Close_requires_received_quantity_invoice_match_and_no_blocking_case()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", SupplierId = Guid.NewGuid(), Currency = "VND", Status = OrderStatus.PartiallyReceived };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, AcceptedQuantity = 96, UnitPriceMinor = 10 }; order.Lines.Add(line); db.PurchaseOrders.Add(order); await db.SaveChangesAsync();
        var api = new OrdersController(db, new Buyer());
        var command = new CloseOrderCommand(1, "Completed", "evidence");
        Assert.IsType<ConflictObjectResult>(await api.Close(order.Id, command));
        line.AcceptedQuantity = 100; await db.SaveChangesAsync();
        Assert.IsType<ConflictObjectResult>(await api.Close(order.Id, command));
        var invoice = new SupplierInvoice { LegalEntityId = "LE", SupplierId = order.SupplierId, PurchaseOrderId = order.Id, InvoiceNumber = "INV", Currency = "VND", EvidenceReference = "invoice" };
        invoice.Lines.Add(new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = line.Id, Quantity = 100, UnitPriceMinor = 10 }); db.SupplierInvoices.Add(invoice); await db.SaveChangesAsync();
        Assert.IsType<ConflictObjectResult>(await api.Close(order.Id, command));
        db.FinanceMatchProjections.Add(new FinanceMatchProjection { LegalEntityId = "LE", MatchId = "M", MatchVersion = 1, SupplierInvoiceId = invoice.Id, Status = "MATCHED", PayloadJson = "{}" });
        var exception = new ExceptionCase { LegalEntityId = "LE", ReferenceId = order.Id.ToString(), ReasonCode = "BLOCK", Owner = "buyer" }; db.ExceptionCases.Add(exception); await db.SaveChangesAsync();
        Assert.IsType<ConflictObjectResult>(await api.Close(order.Id, command));
        exception.Status = ExceptionStatus.Closed; await db.SaveChangesAsync();
        Assert.IsType<OkObjectResult>(await api.Close(order.Id, command));
        Assert.Equal(OrderStatus.Closed, order.Status); Assert.Equal(2, order.Version);
        Assert.IsType<ConflictObjectResult>(await api.Close(order.Id, command));
        Assert.Equal(1, await db.AuditEvents.CountAsync());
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
