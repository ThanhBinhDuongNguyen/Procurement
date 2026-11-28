using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class OrderAmendmentTests
{
    [Fact]
    public async Task Reapproved_price_moves_only_cancelled_source_commitment_and_preserves_other_PO_funding()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var supplier = new Supplier { LegalEntityId = "LE", Code = "SUP", Name = "Test", CountryCode = "VN", TaxIdentity = "TEST", Status = SupplierStatus.Verified };
        var old = new PurchaseRequest { LegalEntityId = "LE", Code = "OLD", CostCenter = "CC", Currency = "VND", CreatedBy = "requester", Status = RequestStatus.Cancelled };
        var first = new PurchaseRequestLine { PurchaseRequestId = old.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 10 };
        var other = new PurchaseRequestLine { PurchaseRequestId = old.Id, SkuId = "OTHER", Uom = "EA", RequestedQuantity = 20, EstimatedUnitPriceMinor = 10 }; old.Lines.AddRange(new[] { first, other });
        var revised = new PurchaseRequest { LegalEntityId = "LE", Code = "REAPPROVED", CostCenter = "CC", Currency = "VND", CreatedBy = "requester", Status = RequestStatus.Approved };
        var source = new PurchaseRequestLine { PurchaseRequestId = revised.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 12 }; revised.Lines.Add(source);
        var budget = new BudgetPolicy { LegalEntityId = "LE", CostCenter = "CC", Currency = "VND", Period = "2026-11", LimitMinor = 5000, CommittedMinor = 2400 };
        var oldCommitment = new BudgetCommitment { PurchaseRequestId = old.Id, BudgetPolicyId = budget.Id, AmountMinor = 1200, Released = true };
        var newCommitment = new BudgetCommitment { PurchaseRequestId = revised.Id, BudgetPolicyId = budget.Id, AmountMinor = 1200 };
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", SupplierId = supplier.Id };
        order.Lines.Add(new PurchaseOrderLine { PurchaseOrderId = order.Id, PurchaseRequestLineId = first.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, UnitPriceMinor = 10 });
        var otherOrder = new PurchaseOrder { LegalEntityId = "LE", Code = "OTHER-PO", WarehouseId = "WH", Currency = "VND", SupplierId = supplier.Id, Status = OrderStatus.Issued };
        otherOrder.Lines.Add(new PurchaseOrderLine { PurchaseOrderId = otherOrder.Id, PurchaseRequestLineId = other.Id, SkuId = "OTHER", Uom = "EA", OrderedQuantity = 20, UnitPriceMinor = 10 });
        db.Suppliers.Add(supplier); db.PurchaseRequests.AddRange(old, revised); db.BudgetPolicies.Add(budget); db.BudgetCommitments.AddRange(oldCommitment, newCommitment); db.PurchaseOrders.AddRange(order, otherOrder); await db.SaveChangesAsync();
        var maker = new OrderAmendmentsController(db, new Actor("maker")); var checker = new OrderAmendmentsController(db, new Actor("checker"));
        Assert.IsType<OkObjectResult>(await maker.Propose(order.Id, new AmendmentCommand(1, supplier.Id, "Net30", "Approved revised price", "PR reapproval", new[] { new AmendmentLine(source.Id, 100, 12) })));
        Assert.IsType<OkObjectResult>(await checker.Review((await db.OrderAmendments.SingleAsync()).Id, "approve", new AmendmentReview(1, "Review replacement PR")));
        Assert.Equal(1400, budget.CommittedMinor); Assert.Equal(1000, oldCommitment.ReleasedMinor); Assert.Equal(0, newCommitment.ReleasedMinor);
        Assert.Equal(12, (await db.PurchaseOrderLines.SingleAsync(x => x.PurchaseOrderId == order.Id)).UnitPriceMinor);
        Assert.Equal(20m, (await db.PurchaseOrderLines.SingleAsync(x => x.PurchaseOrderId == otherOrder.Id)).OrderedQuantity);
    }
    [Fact]
    public async Task Material_amendment_needs_approved_PR_and_independent_review_before_reissue()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var supplier = new Supplier { LegalEntityId = "LE", Code = "SUP", Name = "Test", CountryCode = "VN", TaxIdentity = "TEST", Status = SupplierStatus.Verified };
        var request = new PurchaseRequest { LegalEntityId = "LE", Code = "PR", CostCenter = "CC", Currency = "VND", CreatedBy = "requester", Status = RequestStatus.Approved };
        var source = new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 10 }; request.Lines.Add(source);
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", SupplierId = supplier.Id };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, PurchaseRequestLineId = source.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, UnitPriceMinor = 10 }; order.Lines.Add(line);
        db.Suppliers.Add(supplier); db.PurchaseRequests.Add(request); db.PurchaseOrders.Add(order); await db.SaveChangesAsync();
        var maker = new OrderAmendmentsController(db, new Actor("maker")); var checker = new OrderAmendmentsController(db, new Actor("checker"));
        var command = new AmendmentCommand(1, supplier.Id, "Net30", "Reduce purchase / new terms", "supplier quote", new[] { new AmendmentLine(source.Id, 80, 10) });
        Assert.IsType<ConflictObjectResult>(await maker.Propose(order.Id, command with { Lines = new[] { new AmendmentLine(source.Id, 80, 12) } }));
        Assert.IsType<OkObjectResult>(await maker.Propose(order.Id, command));
        Assert.Equal(100m, line.OrderedQuantity); Assert.Equal("DueOnReceipt", order.PaymentTerms);
        var issue = new OrdersController(db, new Actor("maker")) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        Assert.IsType<ConflictObjectResult>(await issue.Issue(order.Id, new VersionCommand(2)));
        var proposal = await db.OrderAmendments.SingleAsync();
        Assert.IsType<ForbidResult>(await maker.Review(proposal.Id, "approve", new AmendmentReview(1, "self")));
        Assert.IsType<OkObjectResult>(await checker.Review(proposal.Id, "approve", new AmendmentReview(1, "independent review")));
        Assert.Equal("Net30", order.PaymentTerms); Assert.Equal(OrderStatus.Draft, order.Status); Assert.Equal(80m, (await db.PurchaseOrderLines.SingleAsync()).OrderedQuantity);
        Assert.Contains("100", proposal.OriginalSnapshotJson); Assert.Contains("80", proposal.ReplacementJson);
        Assert.IsType<OkObjectResult>(await issue.Issue(order.Id, new VersionCommand(3)));
        Assert.Equal(OrderStatus.Issued, order.Status); Assert.Equal(4, order.IssuedVersion); Assert.Equal(1, await db.OutboxMessages.CountAsync());
        Assert.IsType<ConflictObjectResult>(await checker.Review(proposal.Id, "approve", new AmendmentReview(2, "repeat")));
    }
    private sealed class Actor(string name) : ICurrentActor
    {
        public string UserId => name;
        public IReadOnlySet<string> Roles => new HashSet<string> { "Buyer", "Approver" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
