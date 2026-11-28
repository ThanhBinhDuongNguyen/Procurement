using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ReceiptCorrectionTests
{
    [Fact]
    public async Task Correction_creates_linked_receipt_and_preserves_original_QC_evidence()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.PartiallyReceived };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, AcceptedQuantity = 96, RejectedQuantity = 2, UnitPriceMinor = 10 }; order.Lines.Add(line);
        var receipt = new Receipt { LegalEntityId = "LE", PurchaseOrderId = order.Id, GrnId = "GRN", QcId = "QC", Status = ReceiptStatus.QcConfirmed };
        var original = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = line.Id, CountedQuantity = 98, AcceptedQuantity = 96, RejectedQuantity = 2, EvidenceReference = "original-photos" }; receipt.Lines.Add(original);
        db.PurchaseOrders.Add(order); db.Receipts.Add(receipt); await db.SaveChangesAsync();
        var maker = new ReceiptCorrectionsController(db, new Actor("maker")); var checker = new ReceiptCorrectionsController(db, new Actor("checker"));
        var command = new CorrectionCommand(1, "GRN-C1", "QC-C1", "QC reinspection", "review-photos", new[] { new QcLine(line.Id, 98, 94, 4, "corrected-photos") });
        Assert.IsType<BadRequestObjectResult>(await maker.Propose(receipt.Id, command with { Lines = new[] { new QcLine(line.Id, 101, 101, 0, "over") } }));
        Assert.IsType<OkObjectResult>(await maker.Propose(receipt.Id, command));
        Assert.Equal(96m, line.AcceptedQuantity);
        var proposal = await db.ReceiptCorrections.SingleAsync();
        Assert.IsType<ForbidResult>(await maker.Review(proposal.Id, "approve", new CorrectionReview(1, "self")));
        Assert.IsType<OkObjectResult>(await checker.Review(proposal.Id, "approve", new CorrectionReview(1, "independent QC review")));
        Assert.Equal(ReceiptStatus.Corrected, receipt.Status); Assert.Equal(96m, original.AcceptedQuantity); Assert.Equal(2m, original.RejectedQuantity); Assert.Equal("original-photos", original.EvidenceReference); Assert.True(original.Superseded); Assert.Equal(0m, original.EligibleAcceptedQuantity);
        Assert.Equal(94m, line.AcceptedQuantity); Assert.Equal(4m, line.RejectedQuantity); Assert.Equal(6m, line.OpenQuantity);
        var replacement = await db.Receipts.Include(x => x.Lines).SingleAsync(x => x.Id == proposal.ReplacementReceiptId); Assert.Equal(94m, replacement.Lines.Single().AcceptedQuantity); Assert.Equal("corrected-photos", replacement.Lines.Single().EvidenceReference);
        Assert.IsType<ConflictObjectResult>(await checker.Review(proposal.Id, "approve", new CorrectionReview(2, "retry")));
        Assert.Equal(2, await db.Receipts.CountAsync()); Assert.Equal(2, await db.AuditEvents.CountAsync());
        var qc = new ReceiptsController(db, new Actor("maker"));
        Assert.IsType<OkObjectResult>(await qc.Confirm(new QcCommand("LE", "REPLACE", "REPLACE-QC", order.Id, new[] { new QcLine(line.Id, 6, 6, 0, "replacement") })));
        Assert.Equal(0m, line.OpenQuantity);
        db.Entry(original).Property(x => x.AcceptedQuantity).CurrentValue = 1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
    private sealed class Actor(string name) : ICurrentActor
    {
        public string UserId => name;
        public IReadOnlySet<string> Roles => new HashSet<string> { "WarehouseQc", "Approver" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
