using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ReceiptCsvTests
{
    [Fact]
    public void Parser_preserves_quoted_commas_quotes_and_multiline_evidence()
    {
        var csv = "\uFEFF" + string.Join(',', ReceiptCsvReader.Headers) + "\r\nG,Q,P,L,S,1,1,0,\"photo, \"\"one\"\"\r\nline2\"\r\n";
        var row = Assert.Single(ReceiptCsvReader.Read(csv));
        Assert.Equal("photo, \"one\"\r\nline2", row.Fields[8]);
        Assert.Throws<ArgumentException>(() => ReceiptCsvReader.Read("wrong,header\n1,2"));
    }
    [Fact]
    public async Task Invalid_line_rejects_whole_GRN_while_other_GRN_commits_once()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", SupplierId = Guid.NewGuid(), WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued };
        var first = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "A", Uom = "EA", SourceLineCode = "POL-A", OrderedQuantity = 100 };
        var second = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "B", Uom = "EA", SourceLineCode = "POL-B", OrderedQuantity = 100 };
        order.Lines.AddRange([first, second]); db.PurchaseOrders.Add(order); await db.SaveChangesAsync();
        var csv = string.Join(',', ReceiptCsvReader.Headers) + "\nBAD,Q1,PO,POL-A,A,5,5,0,proof\nBAD,Q1,PO,POL-B,B,invalid,5,0,proof\nGOOD,Q2,PO,POL-B,B,3,3,0,proof\nGOOD,Q2,PO,POL-B,B,3,3,0,proof\n";
        var api = new ImportsController(db, new Actor());
        Assert.IsType<OkObjectResult>(await api.PreviewCsv(new ReceiptCsvCommand("LE", csv)));
        Assert.Equal(0, await db.Receipts.CountAsync());
        var batch = await db.ImportBatches.SingleAsync(); Assert.Equal(csv, batch.OriginalSource);
        Assert.Equal(new[] { "Rejected", "Accepted", "Duplicate" }, (await db.ImportEvidence.OrderBy(x => x.RowNumber).ToListAsync()).Select(x => x.Status));
        Assert.IsType<OkObjectResult>(await api.Commit(batch.Id, new CommitImport(1, batch.Checksum)));
        Assert.Equal(0m, first.AcceptedQuantity); Assert.Equal(3m, second.AcceptedQuantity); Assert.Equal(1, await db.Receipts.CountAsync());
    }
    private sealed class Actor : ICurrentActor
    {
        public string UserId => "qc";
        public IReadOnlySet<string> Roles => new HashSet<string> { "WarehouseQc" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
