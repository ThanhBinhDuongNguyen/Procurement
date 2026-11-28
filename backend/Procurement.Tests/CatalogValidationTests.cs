using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class CatalogValidationTests
{
    [Fact]
    public async Task PR_rejects_wrong_step_uom_and_rechecks_blocked_SKU_on_submit()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var catalog = new CatalogItem { LegalEntityId = "LE", SkuId = "SKU", Name = "Test", Uom = "KG", QuantityStep = .25m };
        db.CatalogItems.Add(catalog); await db.SaveChangesAsync();
        var api = new RequestsController(db, new Requester()) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        CreateRequest Command(decimal quantity, string uom = "KG") => new("LE", "PR1", "CC", "VND", DateTimeOffset.UtcNow.AddDays(10), new[] { new CreateRequestLine("SKU", uom, quantity, 100) });
        Assert.IsType<BadRequestObjectResult>(await api.Create(Command(.3m)));
        Assert.IsType<BadRequestObjectResult>(await api.Create(Command(1m, "EA")));
        Assert.Equal(0, await db.PurchaseRequests.CountAsync());
        Assert.IsType<CreatedAtActionResult>(await api.Create(Command(1.25m)));
        var request = await db.PurchaseRequests.SingleAsync();
        catalog.Purchasable = false; catalog.Version++; await db.SaveChangesAsync();
        Assert.IsType<BadRequestObjectResult>(await api.Submit(request.Id, new VersionCommand(1)));
        Assert.Equal(RequestStatus.Draft, request.Status); Assert.Equal(0, await db.RequestRevisions.CountAsync());
        catalog.Purchasable = true; catalog.Version++; await db.SaveChangesAsync();
        Assert.IsType<OkObjectResult>(await api.Submit(request.Id, new VersionCommand(1)));
        Assert.Equal(1, await db.RequestRevisions.CountAsync());
    }
    [Fact]
    public async Task Returned_PR_can_be_revised_without_changing_submitted_snapshot()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        db.CatalogItems.Add(new CatalogItem { LegalEntityId = "LE", SkuId = "SKU", Name = "Test", Uom = "EA", QuantityStep = 1 }); await db.SaveChangesAsync();
        var api = new RequestsController(db, new Requester()) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        await api.Create(new CreateRequest("LE", "PR", "CC", "VND", DateTimeOffset.UtcNow.AddDays(5), new[] { new CreateRequestLine("SKU", "EA", 10, 100) }));
        var request = await db.PurchaseRequests.SingleAsync();
        await api.Submit(request.Id, new VersionCommand(1));
        var original = (await db.RequestRevisions.SingleAsync()).SnapshotJson;
        Assert.IsType<ConflictObjectResult>(await api.Update(request.Id, new UpdateRequest(2, "CC", "VND", DateTimeOffset.UtcNow.AddDays(5), new[] { new CreateRequestLine("SKU", "EA", 20, 100) }, "change")));
        request.Status = RequestStatus.Rejected; request.Version++; await db.SaveChangesAsync();
        Assert.IsType<OkObjectResult>(await api.Update(request.Id, new UpdateRequest(3, "CC2", "VND", DateTimeOffset.UtcNow.AddDays(6), new[] { new CreateRequestLine("SKU", "EA", 20, 100) }, "Corrected demand")));
        Assert.Equal(20m, request.Lines.Single().RequestedQuantity);
        Assert.Equal(original, (await db.RequestRevisions.SingleAsync()).SnapshotJson);
        Assert.IsType<OkObjectResult>(await api.Submit(request.Id, new VersionCommand(4)));
        var revisions = await db.RequestRevisions.OrderBy(x => x.RequestVersion).ToListAsync();
        Assert.Equal(2, revisions.Count); Assert.Equal(original, revisions[0].SnapshotJson); Assert.NotEqual(original, revisions[1].SnapshotJson);
    }
    private sealed class Requester : ICurrentActor
    {
        public string UserId => "requester";
        public IReadOnlySet<string> Roles => new HashSet<string> { "Requester" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
