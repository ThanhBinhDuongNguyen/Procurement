using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ApprovalPolicyTests
{
    [Fact]
    public async Task Split_demand_uses_total_and_submitted_policy_version_with_independent_tier_review()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var policies = new ApprovalPoliciesController(db, new Actor("admin", "Admin"));
        var policy = new ApprovalPolicyCommand("LE", "CC", "VND", 0, true, new[] { new ApprovalBand(100, "Approver"), new ApprovalBand(1000, "SeniorApprover") });
        Assert.IsType<OkObjectResult>(await policies.Create(policy));
        Assert.IsType<ConflictObjectResult>(await policies.Create(policy));
        db.CatalogItems.Add(new CatalogItem { LegalEntityId = "LE", SkuId = "SKU", Name = "Item", Uom = "EA", QuantityStep = 1 });
        var needBy = DateTimeOffset.UtcNow.AddMonths(1);
        db.BudgetPolicies.Add(new BudgetPolicy { LegalEntityId = "LE", CostCenter = "CC", Currency = "VND", Period = needBy.ToString("yyyy-MM"), LimitMinor = 1000 });
        PurchaseRequest Request(string code) { var item = new PurchaseRequest { LegalEntityId = "LE", Code = code, CostCenter = "CC", Currency = "VND", CreatedBy = "maker", NeedByUtc = needBy }; item.Lines.Add(new PurchaseRequestLine { PurchaseRequestId = item.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 80, EstimatedUnitPriceMinor = 1 }); return item; }
        var first = Request("PR1"); var second = Request("PR2"); db.PurchaseRequests.AddRange(first, second); await db.SaveChangesAsync();
        var maker = new RequestsController(db, new Actor("maker", "Requester"));
        Assert.IsType<UnprocessableEntityObjectResult>(await maker.Submit(first.Id, new VersionCommand(1)));
        first.DemandReference = "DEMAND"; second.DemandReference = "DEMAND"; await db.SaveChangesAsync();
        Assert.IsType<UnprocessableEntityObjectResult>(await maker.Submit(first.Id, new VersionCommand(1)));
        first.SplitReason = "Different delivery dates"; second.SplitReason = "Different delivery dates"; await db.SaveChangesAsync();
        Assert.IsType<OkObjectResult>(await maker.Submit(first.Id, new VersionCommand(1)));
        Assert.IsType<OkObjectResult>(await maker.Submit(second.Id, new VersionCommand(1)));
        var snapshot = await db.RequestRevisions.SingleAsync(x => x.PurchaseRequestId == first.Id);
        Assert.Equal(160, snapshot.DemandAmountMinor); Assert.Equal("SeniorApprover", snapshot.RequiredApprovalRole); Assert.Equal(1, snapshot.ApprovalPolicyVersion);
        // New configuration must not silently lower an already submitted request's tier.
        Assert.IsType<OkObjectResult>(await policies.Create(policy with { ExpectedPolicyVersion = 1, Bands = new[] { new ApprovalBand(1000, "Approver") } }));
        var low = new RequestsController(db, new Actor("reviewer", "Approver"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => low.Approve(first.Id, new DecisionCommand(2, "below tier")));
        var senior = new RequestsController(db, new Actor("senior", "Approver", "SeniorApprover"));
        Assert.IsType<OkObjectResult>(await senior.Approve(first.Id, new DecisionCommand(2, "Total demand reviewed")));
        Assert.Equal(80, (await db.BudgetPolicies.SingleAsync()).CommittedMinor);
        var extra = Request("PR3"); extra.DemandReference = "DEMAND"; extra.SplitReason = "Added demand"; db.PurchaseRequests.Add(extra); await db.SaveChangesAsync();
        Assert.IsType<ConflictObjectResult>(await senior.Approve(second.Id, new DecisionCommand(2, "stale demand")));
        Assert.Equal(RequestStatus.Submitted, second.Status);
        Assert.Equal(160, snapshot.DemandAmountMinor);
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
