using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class MasterAndPoImportTests
{
    [Fact]
    public async Task Sku_csv_requires_unit_step_policy_and_preserves_scope_preview_and_replay()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var api = new ImportsController(db, new Actor("Admin"));
        const string csv = "legalEntityId,skuId,name,uom,serialRequired\nLE,SKU,Item,EA,false\nOTHER,SECRET,Invalid scope,EA,false\nLE,SKU,Item,EA,false";
        Assert.IsType<OkObjectResult>(await api.PreviewSkuCsv(new SkuCsvCommand("LE", csv)));
        Assert.Equal(1, await db.ImportEvidence.CountAsync(x => x.Status == "Pending")); Assert.Equal(0, await db.CatalogItems.CountAsync());
        Assert.IsType<OkObjectResult>(await api.PreviewSkuCsv(new SkuCsvCommand("LE", csv, "1")));
        var batch = await db.ImportBatches.SingleAsync(x => db.ImportEvidence.Any(e => e.ImportBatchId == x.Id && e.Status == "Accepted"));
        Assert.Equal(csv, batch.OriginalSource); Assert.Equal(0, await db.CatalogItems.CountAsync());
        Assert.IsType<OkObjectResult>(await api.Commit(batch.Id, new CommitImport(1, batch.Checksum)));
        Assert.IsType<OkObjectResult>(await api.Commit(batch.Id, new CommitImport(1, batch.Checksum)));
        Assert.Equal(1, await db.CatalogItems.CountAsync()); Assert.Equal("SKU", (await db.CatalogItems.SingleAsync()).SkuId);
        Assert.Equal(1, await db.CommittedImportSources.CountAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new ImportsController(db, new Actor("WarehouseQc")).Commit(batch.Id, new CommitImport(2, batch.Checksum)));
    }
    [Fact]
    public async Task PO_csv_groups_lines_requires_approved_mapping_and_commits_draft_with_source_line_codes()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var supplier = new Supplier { LegalEntityId = "LE", Code = "SUP", Name = "Supplier", CountryCode = "VN", TaxIdentity = "TEST", Status = SupplierStatus.Verified };
        var request = new PurchaseRequest { LegalEntityId = "LE", Code = "PR", CostCenter = "CC", Currency = "VND", CreatedBy = "requester", Status = RequestStatus.Approved };
        var line = new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 10 }; request.Lines.Add(line);
        db.Suppliers.Add(supplier); db.PurchaseRequests.Add(request); db.CatalogItems.Add(new CatalogItem { LegalEntityId = "LE", SkuId = "SKU", Name = "Item", Uom = "EA", QuantityStep = 1 }); await db.SaveChangesAsync();
        var api = new ImportsController(db, new Actor("Buyer")) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        const string csv = "legalEntityId,vendorId,poId,poVersion,poLineId,warehouseId,skuId,qty,unitPriceMinor,currency\nLE,SUP,IMPORTED,3,EXT-L1,WH,SKU,60,10,VND\nLE,SUP,IMPORTED,3,EXT-L2,WH,SKU,40,10,VND\nLE,SUP,IMPORTED,3,EXT-L2,WH,SKU,40,10,VND";
        await api.PreviewPoCsv(new PoCsvCommand("LE", csv, PaymentTerms: "Net30"));
        Assert.Equal(1, await db.ImportEvidence.CountAsync(x => x.Status == "Pending")); Assert.Equal(0, await db.PurchaseOrders.CountAsync());
        var original = await db.ImportBatches.SingleAsync();
        await api.PreviewPoCsv(new PoCsvCommand("LE", csv, new() { ["EXT-L1"] = line.Id, ["EXT-L2"] = line.Id }, "Net30", original.Id, 1, "Approved PR mappings provided"));
        Assert.Equal("Superseded", original.Status);
        var batch = await db.ImportBatches.SingleAsync(x => db.ImportEvidence.Any(e => e.ImportBatchId == x.Id && e.Status == "Accepted"));
        Assert.Equal(0, await db.PurchaseOrders.CountAsync());
        Assert.IsType<OkObjectResult>(await api.Commit(batch.Id, new CommitImport(1, batch.Checksum)));
        var order = await db.PurchaseOrders.Include(x => x.Lines).SingleAsync();
        Assert.Equal(OrderStatus.Draft, order.Status); Assert.Equal(1, order.Version); Assert.Equal("Net30", order.PaymentTerms); Assert.Equal(100m, order.Lines.Sum(x => x.OrderedQuantity)); Assert.Equal(new[] { "EXT-L1", "EXT-L2" }, order.Lines.OrderBy(x => x.SourceLineCode).Select(x => x.SourceLineCode));
        Assert.Equal(0, await db.OutboxMessages.CountAsync()); Assert.Equal(1, await db.CommittedImportSources.CountAsync());
        Assert.IsType<OkObjectResult>(await api.Commit(batch.Id, new CommitImport(1, batch.Checksum))); Assert.Equal(1, await db.PurchaseOrders.CountAsync());
    }
    [Fact]
    public async Task Pending_PO_revalidation_rechecks_dependencies_without_mutating_raw_or_creating_PO()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var request = new PurchaseRequest { LegalEntityId = "LE", Code = "PR", CostCenter = "CC", Currency = "VND", CreatedBy = "requester", Status = RequestStatus.Approved };
        var source = new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 10 }; request.Lines.Add(source);
        db.PurchaseRequests.Add(request); db.CatalogItems.Add(new CatalogItem { LegalEntityId = "LE", SkuId = "SKU", Name = "Item", Uom = "EA", QuantityStep = 1 }); await db.SaveChangesAsync();
        var api = new ImportsController(db, new Actor("Buyer")) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        const string csv = "legalEntityId,vendorId,poId,poVersion,poLineId,warehouseId,skuId,qty,unitPriceMinor,currency\nLE,SUP,RECHECK,1,EXT-L1,WH,SKU,10,10,VND";
        await api.PreviewPoCsv(new PoCsvCommand("LE", csv, new() { ["EXT-L1"] = source.Id }, "Net30"));
        var batch = await db.ImportBatches.SingleAsync(); var row = await db.ImportEvidence.SingleAsync(); var raw = row.Raw; Assert.Equal("Pending", row.Status);
        db.Suppliers.Add(new Supplier { LegalEntityId = "LE", Code = "SUP", Name = "Supplier", CountryCode = "VN", TaxIdentity = "TEST", Status = SupplierStatus.Verified }); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new ImportsController(db, new Actor("WarehouseQc")).Revalidate(batch.Id, new RevalidateImport(1, "wrong role")));
        Assert.IsType<OkObjectResult>(await api.Revalidate(batch.Id, new RevalidateImport(1, "Verified supplier mapping now available")));
        Assert.Equal("Accepted", row.Status); Assert.Equal(raw, row.Raw); Assert.Equal(2, batch.Version); Assert.Equal(0, await db.PurchaseOrders.CountAsync());
        Assert.IsType<ConflictObjectResult>(await api.Commit(batch.Id, new CommitImport(1, batch.Checksum)));
        Assert.IsType<OkObjectResult>(await api.Commit(batch.Id, new CommitImport(2, batch.Checksum))); Assert.Equal(1, await db.PurchaseOrders.CountAsync());
    }
    private sealed class Actor(string role) : ICurrentActor
    {
        public string UserId => role;
        public IReadOnlySet<string> Roles => new HashSet<string> { role };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
