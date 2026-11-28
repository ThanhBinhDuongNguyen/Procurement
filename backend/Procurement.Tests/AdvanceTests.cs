using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class AdvanceTests
{
    [Fact]
    public async Task Advance_requires_terms_independent_approval_and_versioned_Finance_settlement_evidence()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued };
        order.Lines.Add(new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, UnitPriceMinor = 10 }); db.PurchaseOrders.Add(order); await db.SaveChangesAsync();
        var maker = new AdvancesController(db, new Actor("maker")); var checker = new AdvancesController(db, new Actor("checker"));
        var command = new AdvanceCommand(1, 200, "Supplier advance", "contract terms");
        Assert.IsType<UnprocessableEntityObjectResult>(await maker.Propose(order.Id, command));
        order.AllowsAdvance = true; await db.SaveChangesAsync();
        Assert.IsType<ConflictObjectResult>(await maker.Propose(order.Id, command with { AmountMinor = 1001 }));
        Assert.IsType<OkObjectResult>(await maker.Propose(order.Id, command));
        var value = await db.PurchaseAdvances.SingleAsync();
        Assert.IsType<ForbidResult>(await maker.Review(value.Id, "approve", new AdvanceReview(1, "self")));
        Assert.IsType<OkObjectResult>(await checker.Review(value.Id, "approve", new AdvanceReview(1, "independent approval")));
        Assert.Equal(0, await db.AdvanceProjections.CountAsync());
        var finance = new AdvancesController(db, new Actor("finance")) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("source", "FIN") }, "connector")) } } };
        var evidence = new AdvanceEvidence("LE", value.Id, 1, "VND", 200, 0, "Finance paid snapshot");
        Assert.IsType<OkObjectResult>(await finance.FinanceEvidence(evidence));
        Assert.IsType<OkObjectResult>(await finance.FinanceEvidence(evidence));
        Assert.IsType<ConflictObjectResult>(await finance.FinanceEvidence(evidence with { AppliedMinor = 1 }));
        Assert.IsType<BadRequestObjectResult>(await finance.FinanceEvidence(evidence with { SourceVersion = 2, AppliedMinor = 201 }));
        Assert.Equal(200m, await AdvanceObligations.UnappliedAsync(db, order.Id));
        var orders = new OrdersController(db, new Actor("buyer"));
        Assert.IsType<ConflictObjectResult>(await orders.Close(order.Id, new CloseOrderCommand(order.Version, "close", "evidence")));
        Assert.IsType<OkObjectResult>(await finance.FinanceEvidence(evidence with { SourceVersion = 2, AppliedMinor = 200, AuthorizationClosed = true, EvidenceReference = "Finance applied and authorization closed" }));
        Assert.Equal(0m, await AdvanceObligations.UnappliedAsync(db, order.Id)); Assert.Equal("Settled", value.Status);
        Assert.Equal(2, await db.AdvanceProjections.CountAsync()); Assert.Equal(0, await db.FinancePayableEvidence.CountAsync()); Assert.Equal(0, await db.CreditNoteReferences.CountAsync());
        Assert.Equal(4, await db.AuditEvents.CountAsync());
    }
    private sealed class Actor(string name) : ICurrentActor
    {
        public string UserId => name;
        public IReadOnlySet<string> Roles => new HashSet<string> { "Buyer", "Approver", "Ap", "Integration" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
