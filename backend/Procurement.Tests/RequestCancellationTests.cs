using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class RequestCancellationTests
{
    [Fact]
    public async Task Cancelling_request_preserves_commitment_already_used_by_PO()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var request = new PurchaseRequest { LegalEntityId = "LE", Code = "PR", CostCenter = "CC", Currency = "VND", CreatedBy = "buyer", Status = RequestStatus.Approved };
        var line = new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 1 }; request.Lines.Add(line);
        var policy = new BudgetPolicy { LegalEntityId = "LE", CostCenter = "CC", Currency = "VND", Period = "2026-11", LimitMinor = 100, CommittedMinor = 100 };
        var po = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", SupplierId = Guid.NewGuid(), WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued };
        po.Lines.Add(new PurchaseOrderLine { PurchaseOrderId = po.Id, PurchaseRequestLineId = line.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 40, UnitPriceMinor = 1 });
        db.PurchaseRequests.Add(request); db.BudgetPolicies.Add(policy); db.PurchaseOrders.Add(po);
        db.BudgetCommitments.Add(new BudgetCommitment { PurchaseRequestId = request.Id, BudgetPolicyId = policy.Id, AmountMinor = 100 }); await db.SaveChangesAsync();
        var api = new RequestsController(db, new Buyer());
        Assert.IsType<OkObjectResult>(await api.Cancel(request.Id, new DecisionCommand(1, "Demand reduced")));
        Assert.Equal(40, policy.CommittedMinor);
        Assert.Equal(RequestStatus.Cancelled, request.Status);
        Assert.Equal(OrderStatus.Issued, po.Status);
        Assert.IsType<ConflictObjectResult>(await api.Cancel(request.Id, new DecisionCommand(2, "Retry")));
        Assert.Equal(40, policy.CommittedMinor);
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
