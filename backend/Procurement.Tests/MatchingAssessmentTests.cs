using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class MatchingAssessmentTests
{
    [Fact]
    public async Task Variance_assessment_persists_evidence_and_opens_blocking_exception_without_Finance_effect()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.PartiallyReceived };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 2, AcceptedQuantity = 1, UnitPriceMinor = 100 }; order.Lines.Add(line);
        var invoice = new SupplierInvoice { LegalEntityId = "LE", SupplierId = order.SupplierId, PurchaseOrderId = order.Id, InvoiceNumber = "INV", Currency = "VND", EvidenceReference = "invoice" };
        invoice.Lines.Add(new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = line.Id, Quantity = 2, UnitPriceMinor = 101 }); db.PurchaseOrders.Add(order); db.SupplierInvoices.Add(invoice); await db.SaveChangesAsync();
        var api = new InvoicesController(db, new Actor());
        Assert.IsType<OkObjectResult>(await api.Assess(invoice.Id, new MatchingAssessment(1, "Invoice / QC reviewed")));
        var assessment = await db.MatchCases.SingleAsync(); Assert.Equal("HOLD", assessment.Status); Assert.Equal(1, assessment.InvoiceVersion); Assert.Contains("HOLD", assessment.SnapshotJson);
        Assert.Equal(ExceptionStatus.WaitingExternal, (await db.ExceptionCases.SingleAsync()).Status);
        Assert.Equal(0, await db.FinanceMatchProjections.CountAsync()); Assert.Equal(0, await db.CreditNoteReferences.CountAsync());
        Assert.IsType<ConflictObjectResult>(await api.Assess(invoice.Id, new MatchingAssessment(1, "stale")));
        Assert.IsType<BadRequestObjectResult>(await api.Assess(invoice.Id, new MatchingAssessment(2, "")));
        Assert.Equal(1, await db.MatchCases.CountAsync()); Assert.Equal(1, await db.AuditEvents.CountAsync());
    }
    private sealed class Actor : ICurrentActor
    {
        public string UserId => "ap";
        public IReadOnlySet<string> Roles => new HashSet<string> { "Ap" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
