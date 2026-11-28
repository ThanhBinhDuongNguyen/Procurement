using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class SourceSwitchTests
{
    [Theory]
    [InlineData("Pending", 0, false)]
    [InlineData("Retry", 1, false)]
    [InlineData("Rejected", 1, false)]
    [InlineData("DeadLetter", 8, false)]
    [InlineData("Cancelled", 1, false)]
    [InlineData("Acknowledged", 1, true)]
    public async Task Cutover_checks_real_outbox_and_cannot_bypass_by_free_text(string status, int attempts, bool leased)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var authority = new SourceAuthority { LegalEntityId = "LE", WarehouseId = "WH", Mode = "Standalone", Writer = "Procurement", Checkpoint = "old" }; db.SourceAuthorities.Add(authority);
        var message = new OutboxMessage { LegalEntityId = "LE", ContractId = "H01", BusinessKey = "PO:2:WH", PayloadJson = "{\"data\":{\"warehouseId\":\"WH\"}}", DeliveryStatus = status, Attempts = attempts, LeaseUntilTicks = leased ? DateTimeOffset.UtcNow.AddMinutes(1).UtcTicks : 0, AcknowledgementJson = status == "Acknowledged" ? "{}" : null }; db.OutboxMessages.Add(message); await db.SaveChangesAsync();
        var maker = new SourcesController(db, new Actor("maker")); var checker = new SourcesController(db, new Actor("checker"));
        Assert.IsType<OkObjectResult>(await maker.Propose(authority.Id, new SwitchCommand(1, "next", new() { ["local"] = "remote" })));
        var proposal = await db.SourceSwitchProposals.SingleAsync();
        Assert.False((await SourceDrain.InspectAsync(db, authority)).Ready);
        Assert.IsType<ConflictObjectResult>(await maker.Advance(proposal.Id, "drain", new SwitchEvidence(1, "I say drained")));
        Assert.Equal("Frozen", proposal.Stage); Assert.Equal(1, proposal.Version); Assert.True(authority.Frozen);
        message.DeliveryStatus = "Acknowledged"; message.AcknowledgementJson = "{\"outcome\":\"ACCEPTED\"}"; message.LeaseUntilTicks = 0; message.Version++; await db.SaveChangesAsync();
        Assert.IsType<OkObjectResult>(await maker.Advance(proposal.Id, "drain", new SwitchEvidence(1, "transport checked")));
        Assert.Contains(message.Id.ToString(), proposal.DrainEvidence); Assert.Contains("Acknowledged", proposal.DrainEvidence);
        Assert.IsType<OkObjectResult>(await maker.Advance(proposal.Id, "reconcile", new SwitchEvidence(2, "reconciliation")));
        message.DeliveryStatus = "Retry"; message.Version++; await db.SaveChangesAsync();
        Assert.IsType<ConflictObjectResult>(await checker.Advance(proposal.Id, "approve", new SwitchEvidence(3, "review")));
        Assert.Equal("Standalone", authority.Mode); Assert.True(authority.Frozen);
    }

    [Fact]
    public async Task Catalog_change_invalidates_manifest_and_pre_cutover_abort_restores_local_writer()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var authority = new SourceAuthority { LegalEntityId = "LE", WarehouseId = "WH", Mode = "Standalone", Writer = "Procurement", Checkpoint = "old" }; db.SourceAuthorities.Add(authority);
        var catalog = new CatalogItem { LegalEntityId = "LE", SkuId = "SKU", Name = "Item", Uom = "EA", QuantityStep = 1 }; db.CatalogItems.Add(catalog); await db.SaveChangesAsync();
        var maker = new SourcesController(db, new Actor("maker")); var checker = new SourcesController(db, new Actor("checker"));
        Assert.IsType<OkObjectResult>(await maker.Propose(authority.Id, new SwitchCommand(1, "next", new() { ["SKU"] = "SKU-REMOTE" })));
        var proposal = await db.SourceSwitchProposals.SingleAsync(); Assert.Contains(catalog.Id.ToString(), proposal.ManifestJson);
        Assert.IsType<OkObjectResult>(await maker.Advance(proposal.Id, "drain", new SwitchEvidence(1, "drain")));
        Assert.IsType<OkObjectResult>(await maker.Advance(proposal.Id, "reconcile", new SwitchEvidence(2, "reconcile")));
        catalog.Version++; catalog.Purchasable = false; await db.SaveChangesAsync();
        Assert.IsType<ConflictObjectResult>(await checker.Advance(proposal.Id, "approve", new SwitchEvidence(3, "review")));
        Assert.IsType<OkObjectResult>(await maker.Advance(proposal.Id, "abort", new SwitchEvidence(3, "catalog changed; prepare again")));
        Assert.False(authority.Frozen); Assert.Equal("Standalone", authority.Mode); Assert.Equal("old", authority.Checkpoint); Assert.Equal("Aborted", proposal.Stage);
        Assert.IsType<ConflictObjectResult>(await checker.Advance(proposal.Id, "approve", new SwitchEvidence(4, "late")));
        Assert.IsType<OkObjectResult>(await maker.Propose(authority.Id, new SwitchCommand(authority.Version, "next-reviewed", new() { ["SKU"] = "SKU-REMOTE" })));
    }

    [Fact]
    public async Task Drain_excludes_other_warehouse_but_holds_unscoped_or_unproven_messages()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var authority = new SourceAuthority { LegalEntityId = "LE", WarehouseId = "WH", Mode = "Standalone", Writer = "Procurement", Checkpoint = "old" };
        db.SourceAuthorities.Add(authority); db.OutboxMessages.Add(new OutboxMessage { LegalEntityId = "LE", ContractId = "H01", BusinessKey = "other", PayloadJson = "{\"data\":{\"warehouseId\":\"OTHER\"}}" }); await db.SaveChangesAsync();
        Assert.True((await SourceDrain.InspectAsync(db, authority)).Ready);
        var broken = new OutboxMessage { LegalEntityId = "LE", ContractId = "H01", BusinessKey = "unknown", PayloadJson = "{}", DeliveryStatus = "Acknowledged" }; db.OutboxMessages.Add(broken); await db.SaveChangesAsync();
        var snapshot = await SourceDrain.InspectAsync(db, authority); Assert.False(snapshot.Ready); Assert.Equal("OUTBOX_SCOPE_UNVERIFIED", snapshot.Messages.Single().Reason);
    }
    [Fact]
    public async Task Cutover_requires_ordered_evidence_and_independent_checker()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var authority = new SourceAuthority { LegalEntityId = "LE", WarehouseId = "WH", Mode = "Standalone", Writer = "Procurement", Checkpoint = "initial" };
        db.SourceAuthorities.Add(authority); await db.SaveChangesAsync();
        var maker = new SourcesController(db, new Actor("maker"));
        var checker = new SourcesController(db, new Actor("checker"));
        Assert.IsType<OkObjectResult>(await maker.Propose(authority.Id, new SwitchCommand(1, "checkpoint", new() { ["local"] = "connected" })));
        var proposal = await db.SourceSwitchProposals.SingleAsync();
        Assert.True(authority.Frozen);
        Assert.IsType<ConflictObjectResult>(await checker.Advance(proposal.Id, "approve", new SwitchEvidence(1, "review")));
        Assert.IsType<OkObjectResult>(await maker.Advance(proposal.Id, "drain", new SwitchEvidence(1, "drain-proof")));
        Assert.IsType<OkObjectResult>(await maker.Advance(proposal.Id, "reconcile", new SwitchEvidence(2, "reconcile-proof")));
        Assert.IsType<ForbidResult>(await maker.Advance(proposal.Id, "approve", new SwitchEvidence(3, "review")));
        Assert.IsType<OkObjectResult>(await checker.Advance(proposal.Id, "approve", new SwitchEvidence(3, "review")));
        Assert.Equal("Connected", authority.Mode);
        Assert.Equal("WMS", authority.Writer);
        Assert.False(authority.Frozen);
        Assert.Equal("checkpoint", authority.Checkpoint);
        Assert.IsType<ConflictObjectResult>(await maker.Initialize(new AuthorityCommand("LE", "WH", "Standalone", "Procurement", "rollback", 0)));
    }
    private sealed class Actor(string name) : ICurrentActor
    {
        public string UserId => name;
        public IReadOnlySet<string> Roles => new HashSet<string> { "Admin", "Approver" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
