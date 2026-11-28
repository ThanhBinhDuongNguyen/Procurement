using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class SupplierHistoryTests
{
    [Fact]
    public async Task Canonical_tax_identity_blocks_format_duplicates_and_lifecycle_history_is_immutable()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var api = new SuppliersController(db, new Actor());
        Assert.IsType<CreatedAtActionResult>(await api.Create(new CreateSupplier("LE", "SUP", "Supplier", "vn", " ０１２.３４５-００１ ")));
        var supplier = await db.Suppliers.SingleAsync(); Assert.Equal("012345001", supplier.TaxIdentity); Assert.Equal("VN", supplier.CountryCode);
        Assert.IsType<ConflictObjectResult>(await api.Create(new CreateSupplier("LE", "DUP", "Duplicate", "VN", "012345001")));
        Assert.Equal(1, await db.Suppliers.CountAsync());
        Assert.IsType<OkObjectResult>(await api.Verify(supplier.Id, new VersionCommand(1)));
        Assert.IsType<OkObjectResult>(await api.Block(supplier.Id, new BlockSupplierCommand(2, "verification withdrawn")));
        var history = await db.SupplierSnapshots.OrderBy(x => x.SupplierVersion).ToListAsync(); Assert.Equal(3, history.Count);
        Assert.Equal(new[] { "Created", "Verified", "Blocked" }, history.Select(x => x.Action)); Assert.Contains("Draft", history[0].SnapshotJson); Assert.Contains("Verified", history[1].SnapshotJson); Assert.Contains("Blocked", history[2].SnapshotJson); Assert.Contains("０１２", history[0].Reason);
        Assert.IsType<OkObjectResult>(await api.History(supplier.Id));
        db.Entry(history[0]).Property(x => x.Reason).CurrentValue = "rewrite"; await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
    private sealed class Actor : ICurrentActor
    {
        public string UserId => "buyer";
        public IReadOnlySet<string> Roles => new HashSet<string> { "Buyer" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string entity) { if (!LegalEntities.Contains(entity)) throw new UnauthorizedAccessException(); }
    }
}
