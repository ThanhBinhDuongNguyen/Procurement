using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class LocalMatchApprovalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Standalone_independent_review_closes_only_current_invoice_and_never_overrides_Finance(bool financeHold)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Open };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 2, AcceptedQuantity = 2, UnitPriceMinor = 10 }; order.Lines.Add(line); db.PurchaseOrders.Add(order);
        var receipt = new Receipt { LegalEntityId = "LE", GrnId = "GRN", QcId = "QC", PurchaseOrderId = order.Id, Status = ReceiptStatus.QcConfirmed }; var receiptLine = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = line.Id, CountedQuantity = 2, AcceptedQuantity = 2 }; receipt.Lines.Add(receiptLine); db.Receipts.Add(receipt); await db.SaveChangesAsync();
        var maker = new InvoicesController(db, new Actor("maker")); var assessor = new InvoicesController(db, new Actor("assessor")); var checker = new InvoicesController(db, new Actor("checker"));
        Assert.IsType<OkObjectResult>(await maker.Create(new InvoiceCommand("LE", order.Id, "INV", "scan", new[] { new InvoiceLineCommand(line.Id, 2, 10) })));
        var invoice = await db.SupplierInvoices.Include(x => x.Lines).SingleAsync();
        Assert.IsType<OkObjectResult>(await maker.Allocate(invoice.Id, new AllocationCommand(1, new[] { new AllocationLineCommand(receiptLine.Id, invoice.Lines.Single().Id, 2) })));
        Assert.IsType<OkObjectResult>(await assessor.Assess(invoice.Id, new MatchingAssessment(invoice.Version, "local matching evidence")));
        var assessment = await db.MatchCases.SingleAsync(); var currentVersion = invoice.Version;
        Assert.IsType<ForbidResult>(await maker.ApproveLocal(invoice.Id, assessment.Id, new LocalMatchDecision(currentVersion, "self invoice review")));
        Assert.IsType<ForbidResult>(await assessor.ApproveLocal(invoice.Id, assessment.Id, new LocalMatchDecision(currentVersion, "self assessment review")));
        var orders = new OrdersController(db, new Actor("buyer")); Assert.IsType<ConflictObjectResult>(await orders.Close(order.Id, new CloseOrderCommand(order.Version, "premature", "proof")));
        if (financeHold)
        {
            db.FinanceMatchProjections.Add(new FinanceMatchProjection { LegalEntityId = "LE", MatchId = "FIN", MatchVersion = 1, SupplierInvoiceId = invoice.Id, Status = "HOLD", PayloadJson = "{}" }); await db.SaveChangesAsync();
            Assert.IsType<ConflictObjectResult>(await checker.ApproveLocal(invoice.Id, assessment.Id, new LocalMatchDecision(currentVersion, "cannot override")));
            Assert.Empty(await db.LocalMatchApprovals.ToListAsync()); Assert.IsType<ConflictObjectResult>(await orders.Close(order.Id, new CloseOrderCommand(order.Version, "blocked", "proof"))); return;
        }
        Assert.IsType<ConflictObjectResult>(await checker.ApproveLocal(invoice.Id, assessment.Id, new LocalMatchDecision(99, "stale")));
        Assert.IsType<OkObjectResult>(await checker.ApproveLocal(invoice.Id, assessment.Id, new LocalMatchDecision(currentVersion, "independent PO/receipt/invoice evidence")));
        Assert.Empty(await db.FinanceMatchProjections.ToListAsync());
        Assert.IsType<OkObjectResult>(await orders.Close(order.Id, new CloseOrderCommand(order.Version, "Procurement obligation complete", "independent local approval")));
        var approval = await db.LocalMatchApprovals.SingleAsync(); Assert.Equal("checker", approval.ApprovedBy); Assert.Equal(invoice.Version, approval.InvoiceVersion);
        db.Entry(approval).Property(x => x.EvidenceReference).CurrentValue = "rewrite"; await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
    private sealed class Actor(string name) : ICurrentActor
    {
        public string UserId => name;
        public IReadOnlySet<string> Roles => new HashSet<string> { "Buyer", "Ap", "Approver" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string entity) { if (!LegalEntities.Contains(entity)) throw new UnauthorizedAccessException(); }
    }
}
