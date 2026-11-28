using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class UnknownPriceTests
{
    [Fact]
    public async Task Unknown_price_reason_requires_independent_acceptance_then_confirmed_price_and_new_budget_approval()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var needBy = DateTimeOffset.UtcNow.AddDays(10);
        db.CatalogItems.Add(new CatalogItem { LegalEntityId = "LE", SkuId = "SKU", Name = "Item", Uom = "EA", QuantityStep = 1 });
        var budget = new BudgetPolicy { LegalEntityId = "LE", CostCenter = "CC", Currency = "VND", Period = needBy.ToString("yyyy-MM"), LimitMinor = 1000 }; db.BudgetPolicies.Add(budget); await db.SaveChangesAsync();
        var maker = new RequestsController(db, new Actor("maker")) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var checker = new RequestsController(db, new Actor("checker"));
        Assert.IsType<CreatedAtActionResult>(await maker.Create(new CreateRequest("LE", "PR", "CC", "VND", needBy, new[] { new CreateRequestLine("SKU", "EA", 2, 0) })));
        var request = await db.PurchaseRequests.SingleAsync();
        Assert.IsType<UnprocessableEntityObjectResult>(await maker.Submit(request.Id, new VersionCommand(1)));
        Assert.IsType<OkObjectResult>(await maker.Update(request.Id, new UpdateRequest(1, "CC", "VND", needBy, new[] { new CreateRequestLine("SKU", "EA", 2, 0) }, "explain pricing", UnknownPriceReason: "Waiting supplier quote")));
        Assert.IsType<OkObjectResult>(await maker.Submit(request.Id, new VersionCommand(2)));
        var revision = await db.RequestRevisions.SingleAsync(); var original = revision.SnapshotJson;
        Assert.IsType<UnprocessableEntityObjectResult>(await checker.Approve(request.Id, new DecisionCommand(3, "cannot reserve zero")));
        Assert.IsType<ForbidResult>(await maker.AcceptPriceException(request.Id, new PriceExceptionDecision(3, "self")));
        Assert.IsType<ConflictObjectResult>(await checker.AcceptPriceException(request.Id, new PriceExceptionDecision(99, "stale")));
        Assert.IsType<BadRequestObjectResult>(await checker.AcceptPriceException(request.Id, new PriceExceptionDecision(3, "")));
        Assert.IsType<OkObjectResult>(await checker.AcceptPriceException(request.Id, new PriceExceptionDecision(3, "independent price clarification")));
        Assert.Equal(RequestStatus.PriceClarification, request.Status); Assert.Equal(0, budget.CommittedMinor); Assert.Empty(await db.BudgetCommitments.ToListAsync());
        var acceptance = await db.PriceExceptionAcceptances.SingleAsync(); Assert.Equal(revision.Id, acceptance.RequestRevisionId); Assert.Equal("Waiting supplier quote", acceptance.Reason);
        Assert.Equal(409, Assert.IsAssignableFrom<ObjectResult>(await checker.Approve(request.Id, new DecisionCommand(4, "not financial approval"))).StatusCode);
        Assert.IsType<OkObjectResult>(await maker.Update(request.Id, new UpdateRequest(4, "CC", "VND", needBy, new[] { new CreateRequestLine("SKU", "EA", 2, 125) }, "supplier quote received")));
        Assert.IsType<OkObjectResult>(await maker.Submit(request.Id, new VersionCommand(5)));
        Assert.IsType<OkObjectResult>(await checker.Approve(request.Id, new DecisionCommand(6, "confirmed quote approved")));
        Assert.Equal(250, budget.CommittedMinor); Assert.Equal(250, (await db.BudgetCommitments.SingleAsync()).AmountMinor); Assert.Equal(RequestStatus.Approved, request.Status);
        Assert.Equal(original, (await db.RequestRevisions.SingleAsync(x => x.Id == revision.Id)).SnapshotJson); Assert.Equal(2, await db.RequestRevisions.CountAsync());
        db.Entry(acceptance).Property(x => x.EvidenceReference).CurrentValue = "rewrite";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
    private sealed class Actor(string name) : ICurrentActor
    {
        public string UserId => name;
        public IReadOnlySet<string> Roles => new HashSet<string> { "Requester", "Buyer", "Approver" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
