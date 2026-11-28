using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ImportFlowTests
{
    [Fact]
    public async Task PROC_IM_preview_has_no_receipt_effect_commit_is_atomic_and_replay_is_stable()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", SupplierId = Guid.NewGuid(), WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100 }; order.Lines.Add(line); db.PurchaseOrders.Add(order); await db.SaveChangesAsync();
        string Raw(string grn, string evidence, decimal quantity) => JsonSerializer.Serialize(new QcCommand("LE", grn, "QC", order.Id, new[] { new QcLine(line.Id, quantity, quantity, 0, evidence) }), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var raw = Raw("GRN1", "proof", 96);
        var api = new ImportsController(db, new QcActor());
        Assert.IsType<OkObjectResult>(await api.Preview(new ImportCommand("LE", new[] { new ImportRow("source1", "Receipt", raw), new ImportRow("invalid", "Receipt", Raw("GRN2", "", 1)), new ImportRow("source1", "Receipt", raw) })));
        Assert.Equal(0, await db.Receipts.CountAsync()); Assert.Equal(0m, line.AcceptedQuantity);
        var batch = await db.ImportBatches.SingleAsync();
        var evidence = await db.ImportEvidence.OrderBy(x => x.RowNumber).ToListAsync(); Assert.Equal(new[] { "Accepted", "Rejected", "Duplicate" }, evidence.Select(x => x.Status));
        Assert.IsType<ConflictObjectResult>(await api.Commit(batch.Id, new CommitImport(99, batch.Checksum)));
        Assert.IsType<OkObjectResult>(await api.Commit(batch.Id, new CommitImport(1, batch.Checksum)));
        Assert.IsType<OkObjectResult>(await api.Commit(batch.Id, new CommitImport(1, batch.Checksum)));
        Assert.Equal(1, await db.Receipts.CountAsync()); Assert.Equal(96m, line.AcceptedQuantity); Assert.Equal(1, await db.CommittedImportSources.CountAsync());
        Assert.IsType<OkObjectResult>(await api.Preview(new ImportCommand("LE", new[] { new ImportRow("source1", "Receipt", Raw("changed", "proof", 1)) })));
        Assert.Contains(await db.ImportEvidence.ToListAsync(), x => x.ErrorCode == "SOURCE_CONFLICT");
    }
    private sealed class QcActor : ICurrentActor
    {
        public string UserId => "qc";
        public IReadOnlySet<string> Roles => new HashSet<string> { "WarehouseQc" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
