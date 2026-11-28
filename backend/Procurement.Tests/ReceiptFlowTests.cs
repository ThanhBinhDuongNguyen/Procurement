using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ReceiptFlowTests
{
    [Fact]
    public async Task IT05_counts_only_accepted_and_replay_cannot_change_obligation()
    {
        var path = Path.Combine(Path.GetTempPath(), $"procurement-qc-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite($"Data Source={path}").Options;
        var order = new PurchaseOrder { LegalEntityId = "LE-01", Code = "PO100", SupplierId = Guid.NewGuid(), WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, UnitPriceMinor = 1 };
        order.Lines.Add(line);
        await using (var db = new ProcurementDbContext(options)) { await db.Database.MigrateAsync(); db.PurchaseOrders.Add(order); await db.SaveChangesAsync(); }
        var first = new QcCommand("LE-01", "GRN1", "QC1", order.Id, new[] { new QcLine(line.Id, 98, 96, 2, "evidence1") });
        var second = new QcCommand("LE-01", "GRN2", "QC2", order.Id, new[] { new QcLine(line.Id, 2, 2, 0, "evidence2") });
        async Task<IActionResult> Confirm(QcCommand command) { await using var db = new ProcurementDbContext(options); return await new ReceiptsController(db, new QcActor()).Confirm(command); }
        Assert.IsType<OkObjectResult>(await Confirm(first));
        Assert.IsType<ContentResult>(await Confirm(first));
        Assert.IsType<ConflictObjectResult>(await Confirm(first with { Lines = new[] { new QcLine(line.Id, 98, 97, 1, "changed") } }));
        Assert.IsType<OkObjectResult>(await Confirm(second));
        Assert.IsType<ContentResult>(await Confirm(second));
        await using var reloaded = new ProcurementDbContext(options);
        var persisted = await reloaded.PurchaseOrderLines.SingleAsync();
        Assert.Equal(2m, persisted.OrderedQuantity - persisted.AcceptedQuantity);
        Assert.Equal(2m, persisted.RejectedQuantity);
        Assert.Equal(2, await reloaded.Receipts.CountAsync());
        Assert.Equal(2, await reloaded.AuditEvents.CountAsync());
    }

    private sealed class QcActor : ICurrentActor
    {
        public string UserId => "qc";
        public IReadOnlySet<string> Roles => new HashSet<string> { "WarehouseQc" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE-01" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string legalEntityId) { if (!LegalEntities.Contains(legalEntityId)) throw new UnauthorizedAccessException(); }
    }
}
