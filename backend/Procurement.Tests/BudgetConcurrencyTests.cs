using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;
using Microsoft.AspNetCore.Http;

namespace Procurement.Tests;

public sealed class BudgetConcurrencyTests
{
    [Fact]
    public async Task Independent_connections_cannot_reserve_same_remaining_budget_twice()
    {
        var file = Path.Combine(Path.GetTempPath(), $"procurement-budget-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite($"Data Source={file};Default Timeout=10").Options;
        var needBy = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        PurchaseRequest Request(string code)
        {
            var request = new PurchaseRequest { LegalEntityId = "LE", Code = code, CostCenter = "CC", Currency = "VND", CreatedBy = "requester", NeedByUtc = needBy, Status = RequestStatus.Submitted };
            request.Lines.Add(new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 80, EstimatedUnitPriceMinor = 1 }); return request;
        }
        var first = Request("PR1"); var second = Request("PR2");
        await using (var seed = new ProcurementDbContext(options))
        {
            await seed.Database.MigrateAsync();
            seed.BudgetPolicies.Add(new BudgetPolicy { LegalEntityId = "LE", CostCenter = "CC", Currency = "VND", Period = "2026-12", LimitMinor = 100 });
            seed.PurchaseRequests.AddRange(first, second); await seed.SaveChangesAsync();
        }
        var ready = new CountdownEvent(2);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<IActionResult> Approve(Guid id, string actor)
        {
            await using var db = new ProcurementDbContext(options);
            await db.Database.OpenConnectionAsync();
            ready.Signal(); await start.Task;
            return await new RequestsController(db, new Approver(actor)).Approve(id, new DecisionCommand(1, "approved"));
        }
        var one = Task.Run(() => Approve(first.Id, "approver1"));
        var two = Task.Run(() => Approve(second.Id, "approver2"));
        Assert.True(ready.Wait(TimeSpan.FromSeconds(10))); start.SetResult();
        var results = await Task.WhenAll(one, two);
        Assert.Single(results.OfType<OkObjectResult>());
        Assert.Single(results.OfType<UnprocessableEntityObjectResult>());
        await using var verify = new ProcurementDbContext(options);
        Assert.Equal(80, (await verify.BudgetPolicies.SingleAsync()).CommittedMinor);
        Assert.Equal(1, await verify.BudgetCommitments.CountAsync());
        Assert.Equal(1, await verify.PurchaseRequests.CountAsync(x => x.Status == RequestStatus.Approved));
        Assert.Equal(1, await verify.PurchaseRequests.CountAsync(x => x.Status == RequestStatus.Submitted));
        Assert.Equal(1, await verify.AuditEvents.CountAsync());
    }
    [Fact]
    public async Task Concurrent_orders_cannot_allocate_more_than_approved_PR_quantity()
    {
        var file = Path.Combine(Path.GetTempPath(), $"procurement-order-race-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite($"Data Source={file};Default Timeout=10").Options;
        var supplier = new Supplier { LegalEntityId = "LE", Code = "SUP", Name = "Test", CountryCode = "VN", TaxIdentity = "TEST", Status = SupplierStatus.Verified };
        var request = new PurchaseRequest { LegalEntityId = "LE", Code = "PR", CostCenter = "CC", Currency = "VND", CreatedBy = "requester", Status = RequestStatus.Approved };
        var line = new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 1 };
        request.Lines.Add(line);
        await using (var seed = new ProcurementDbContext(options)) { await seed.Database.MigrateAsync(); seed.Suppliers.Add(supplier); seed.PurchaseRequests.Add(request); await seed.SaveChangesAsync(); }
        using var ready = new CountdownEvent(2);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<IActionResult> Create(string code)
        {
            await using var db = new ProcurementDbContext(options); await db.Database.OpenConnectionAsync();
            ready.Signal(); await start.Task;
            var api = new OrdersController(db, new Buyer()) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            return await api.Create(new CreateOrder("LE", code, supplier.Id, "WH", "VND", new[] { new CreateOrderLine("SKU", "EA", 60, 1, line.Id) }));
        }
        var one = Task.Run(() => Create("PO1")); var two = Task.Run(() => Create("PO2"));
        Assert.True(ready.Wait(TimeSpan.FromSeconds(10))); start.SetResult();
        var results = await Task.WhenAll(one, two);
        Assert.Single(results.OfType<CreatedResult>()); Assert.Single(results.OfType<ConflictObjectResult>());
        await using var verify = new ProcurementDbContext(options);
        Assert.Equal(1, await verify.PurchaseOrders.CountAsync());
        Assert.Equal(60m, (await verify.PurchaseOrderLines.ToListAsync()).Sum(x => x.OrderedQuantity));
        Assert.Equal(1, await verify.AuditEvents.CountAsync());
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
    private sealed class Approver(string name) : ICurrentActor
    {
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public string UserId => name;
        public IReadOnlySet<string> Roles => new HashSet<string> { "Approver" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
