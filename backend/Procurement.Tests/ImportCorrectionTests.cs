using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ImportCorrectionTests
{
    [Fact]
    public async Task Correction_links_new_preview_preserves_raw_and_prevents_committing_superseded_file()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var api = new ImportsController(db, new Actor()); const string csv = "legalEntityId,skuId,name,uom,serialRequired\nLE,SKU,Item,EA,false";
        await api.PreviewSkuCsv(new SkuCsvCommand("LE", csv, "0"));
        var original = await db.ImportBatches.SingleAsync(); var evidence = await db.ImportEvidence.SingleAsync(); var raw = evidence.Raw;
        var correction = new SkuCsvCommand("LE", csv, "1", original.Id, 1, "Confirmed whole-unit policy");
        Assert.IsType<OkObjectResult>(await api.PreviewSkuCsv(correction));
        var replacement = await db.ImportBatches.SingleAsync(x => x.CorrectionOfBatchId == original.Id);
        Assert.Equal("Superseded", original.Status); Assert.Equal(2, original.Version); Assert.Equal(csv, original.OriginalSource); Assert.Equal(raw, evidence.Raw); Assert.Equal("Rejected", evidence.Status);
        Assert.IsType<ConflictObjectResult>(await api.Commit(original.Id, new CommitImport(2, original.Checksum)));
        Assert.IsType<OkObjectResult>(await api.PreviewSkuCsv(correction)); Assert.Equal(2, await db.ImportBatches.CountAsync());
        Assert.IsType<OkObjectResult>(await api.Commit(replacement.Id, new CommitImport(1, replacement.Checksum))); Assert.Equal(1, await db.CatalogItems.CountAsync());
        Assert.IsType<ConflictObjectResult>(await api.PreviewSkuCsv(correction with { CorrectionOfBatchId = replacement.Id, CorrectionExpectedVersion = 2, CorrectionReason = "Cannot overwrite committed data" }));
        var metadata = JsonSerializer.SerializeToElement(((OkObjectResult)await api.Get(original.Id)).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)); Assert.Equal(replacement.Id, metadata.GetProperty("correctedByBatchId").GetGuid());
        Assert.Contains(await db.AuditEvents.ToListAsync(), x => x.Action == "ImportCorrectionPreviewed");
        db.Entry(evidence).Property(x => x.Raw).CurrentValue = "changed raw";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
    private sealed class Actor : ICurrentActor
    {
        public string UserId => "admin";
        public IReadOnlySet<string> Roles => new HashSet<string> { "Admin" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
