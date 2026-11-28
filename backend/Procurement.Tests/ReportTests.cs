using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ReportTests
{
    [Theory]
    [InlineData("=SUM(A1)")]
    [InlineData(" +cmd")]
    [InlineData("-formula")]
    [InlineData("@reference")]
    [InlineData("\tvalue")]
    public void Csv_text_is_neutralized_while_negative_numbers_remain_numeric(string text)
    {
        Assert.StartsWith("\"'", CsvExport.Text(text));
        Assert.Equal("-125", CsvExport.Number(-125));
        Assert.Equal("\"a\"\"b\"", CsvExport.Text("a\"b"));
    }

    [Fact]
    public async Task Scoped_export_excludes_other_entity_and_records_snapshot_audit()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        PurchaseOrder Order(string scope, string code)
        {
            var order = new PurchaseOrder { LegalEntityId = scope, Code = code, SupplierId = Guid.NewGuid(), WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued };
            order.Lines.Add(new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, AcceptedQuantity = 96, UnitPriceMinor = 10 }); return order;
        }
        db.PurchaseOrders.AddRange(Order("LE-A", "=danger"), Order("LE-B", "HIDDEN-PO")); await db.SaveChangesAsync();
        var api = new ReportsController(db, new Reader());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => api.Export("LE-B"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => api.Summary("LE-B"));
        var result = Assert.IsType<FileContentResult>(await api.Export("LE-A"));
        var csv = Encoding.UTF8.GetString(result.FileContents);
        Assert.Contains("'=danger", csv); Assert.DoesNotContain("HIDDEN-PO", csv);
        var audit = await db.AuditEvents.SingleAsync();
        Assert.Equal("LE-A", audit.LegalEntityId); Assert.Contains("snapshotAt", audit.Detail);
        Assert.IsType<OkObjectResult>(await api.Summary("LE-A"));
    }
    private sealed class Reader : ICurrentActor
    {
        public string UserId => "reader";
        public IReadOnlySet<string> Roles => new HashSet<string>();
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE-A" };
        public void RequireRole(params string[] roles) { throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
