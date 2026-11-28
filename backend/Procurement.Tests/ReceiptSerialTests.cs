using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ReceiptSerialTests
{
    [Fact]
    public async Task Standalone_serials_are_required_unique_and_part_of_business_replay_identity()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 2, UnitPriceMinor = 10, SerialRequired = true }; order.Lines.Add(line); db.PurchaseOrders.Add(order); await db.SaveChangesAsync();
        var api = new ReceiptsController(db, new Actor());
        var command = new QcCommand("LE", "GRN", "QC", order.Id, new[] { new QcLine(line.Id, 1, 1, 0, "evidence") });
        Assert.IsType<UnprocessableEntityObjectResult>(await api.Confirm(command));
        command = command with { Lines = new[] { new QcLine(line.Id, 1, 1, 0, "evidence", new[] { "SERIAL-1" }) } };
        Assert.IsType<OkObjectResult>(await api.Confirm(command));
        Assert.IsType<ContentResult>(await api.Confirm(command));
        Assert.IsType<ConflictObjectResult>(await api.Confirm(command with { Lines = new[] { new QcLine(line.Id, 1, 1, 0, "evidence", new[] { "SERIAL-2" }) } }));
        Assert.IsType<ConflictObjectResult>(await api.Confirm(command with { GrnId = "SECOND", QcId = "SECOND" }));
        Assert.Equal(1, await db.ReceiptSerials.CountAsync()); Assert.Equal(1m, line.AcceptedQuantity);
        Assert.IsType<OkObjectResult>(await api.Get((await db.Receipts.SingleAsync()).Id));
    }
    private sealed class Actor : ICurrentActor
    {
        public string UserId => "qc";
        public IReadOnlySet<string> Roles => new HashSet<string> { "WarehouseQc" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
