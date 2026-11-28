using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class OrderCancellationTests
{
    [Fact]
    public async Task Cancel_only_open_quantity_releases_budget_and_reorder_reserves_it_again()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var request = new PurchaseRequest { LegalEntityId = "LE", Code = "PR", CostCenter = "CC", Currency = "VND", CreatedBy = "requester", Status = RequestStatus.Approved };
        var source = new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 1 }; request.Lines.Add(source);
        var supplier = new Supplier { LegalEntityId = "LE", Code = "SUP", Name = "Test", CountryCode = "VN", TaxIdentity = "TEST", Status = SupplierStatus.Verified };
        var budget = new BudgetPolicy { LegalEntityId = "LE", CostCenter = "CC", Currency = "VND", Period = "2026-11", LimitMinor = 100, CommittedMinor = 100 };
        var commitment = new BudgetCommitment { PurchaseRequestId = request.Id, BudgetPolicyId = budget.Id, AmountMinor = 100 };
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", SupplierId = supplier.Id, Status = OrderStatus.PartiallyReceived };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, PurchaseRequestLineId = source.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, AcceptedQuantity = 96, RejectedQuantity = 2, UnitPriceMinor = 1 }; order.Lines.Add(line);
        db.PurchaseRequests.Add(request); db.Suppliers.Add(supplier); db.BudgetPolicies.Add(budget); db.BudgetCommitments.Add(commitment); db.PurchaseOrders.Add(order); await db.SaveChangesAsync();
        var maker = new OrderCancellationsController(db, new Actor("maker", "Buyer", "Approver")); var checker = new OrderCancellationsController(db, new Actor("checker", "Approver"));
        Assert.IsType<BadRequestObjectResult>(await maker.Propose(order.Id, new CancelOpenCommand(1, "Short close", "proof", new[] { new CancelOpenLine(line.Id, 5) })));
        Assert.IsType<OkObjectResult>(await maker.Propose(order.Id, new CancelOpenCommand(1, "Short close", "proof", new[] { new CancelOpenLine(line.Id, 4) })));
        var proposal = await db.OrderCancellations.SingleAsync(); Assert.Equal(100, budget.CommittedMinor);
        Assert.IsType<ForbidResult>(await maker.Approve(proposal.Id, new CancellationApproval(1, "self")));
        Assert.IsType<OkObjectResult>(await checker.Approve(proposal.Id, new CancellationApproval(1, "Independent verified short close")));
        Assert.Equal(100m, line.OrderedQuantity); Assert.Equal(96m, line.AcceptedQuantity); Assert.Equal(2m, line.RejectedQuantity); Assert.Equal(4m, line.CancelledQuantity); Assert.Equal(0m, line.OpenQuantity);
        Assert.Equal(96, budget.CommittedMinor); Assert.Equal(4, commitment.ReleasedMinor);
        Assert.IsType<ConflictObjectResult>(await checker.Approve(proposal.Id, new CancellationApproval(2, "again")));
        Assert.Throws<ArgumentException>(() => ReceiptRules.Validate(order, new[] { (line.Id, 1m, 1m, 0m, (string?)"late receipt") }));
        var buyer = new OrdersController(db, new Actor("maker", "Buyer")) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        Assert.IsType<ConflictObjectResult>(await buyer.Create(new CreateOrder("LE", "PO2", supplier.Id, "WH", "VND", new[] { new CreateOrderLine("SKU", "EA", 5, 1, source.Id) })));
        Assert.IsType<CreatedResult>(await buyer.Create(new CreateOrder("LE", "PO2", supplier.Id, "WH", "VND", new[] { new CreateOrderLine("SKU", "EA", 4, 1, source.Id) })));
        Assert.Equal(100, budget.CommittedMinor); Assert.Equal(0, commitment.ReleasedMinor);
        Assert.Equal(1, await db.OrderCancellations.CountAsync());
    }
    [Fact]
    public async Task Connected_cancellation_cannot_claim_WMS_outcome_from_local_approval()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 10, UnitPriceMinor = 1 }; order.Lines.Add(line); db.PurchaseOrders.Add(order);
        db.SourceAuthorities.Add(new SourceAuthority { LegalEntityId = "LE", WarehouseId = "WH", Mode = "Connected", Writer = "WMS", Checkpoint = "cutover" }); await db.SaveChangesAsync();
        var maker = new OrderCancellationsController(db, new Actor("maker", "Buyer")); var checker = new OrderCancellationsController(db, new Actor("checker", "Approver"));
        await maker.Propose(order.Id, new CancelOpenCommand(1, "Cancel", "proof", new[] { new CancelOpenLine(line.Id, 10) }));
        Assert.IsType<ConflictObjectResult>(await checker.Approve((await db.OrderCancellations.SingleAsync()).Id, new CancellationApproval(1, "human ticket")));
        Assert.Equal(0m, line.CancelledQuantity); Assert.Equal(10m, line.OpenQuantity);
    }
    private sealed class Actor(string name, params string[] roles) : ICurrentActor
    {
        public string UserId => name;
        public IReadOnlySet<string> Roles => roles.ToHashSet();
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] required) { if (!required.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
