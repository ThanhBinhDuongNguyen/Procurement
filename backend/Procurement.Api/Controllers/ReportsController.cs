using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/reports")]
public sealed class ReportsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    private const string Definition = "procurement-local-v1";

    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] string legalEntityId, [FromQuery] string currency = "VND", [FromQuery] string? warehouseId = null)
    {
        actor.RequireLegalEntity(legalEntityId); if (warehouseId is not null) actor.RequireWarehouse(warehouseId);
        if (string.IsNullOrWhiteSpace(currency)) return BadRequest(new { code = "CURRENCY_REQUIRED" });
        var snapshot = DateTimeOffset.UtcNow;
        await using var tx = await CommandTransaction.BeginAsync(db);
        var orders = await db.VisibleOrders(actor).AsNoTracking().Include(x => x.Lines).Where(x => x.LegalEntityId == legalEntityId && x.Currency == currency && (warehouseId == null || x.WarehouseId == warehouseId)).ToListAsync();
        var active = orders.Where(x => x.Status is OrderStatus.Issued or OrderStatus.Open or OrderStatus.PartiallyReceived).ToArray();
        var visible = db.VisibleOrders(actor);
        var exceptions = await db.VisibleExceptions(actor).AsNoTracking().CountAsync(x => x.LegalEntityId == legalEntityId && x.Status != ExceptionStatus.Closed && (warehouseId == null || visible.Any(o => (x.ReferenceId.ToUpper() == o.Id.ToString().ToUpper() || x.ReferenceId.ToUpper() == o.Code.ToUpper()) && o.WarehouseId == warehouseId)));
        var lines = active.SelectMany(x => x.Lines).ToArray();
        var totalMinor = lines.Sum(x => x.OrderedQuantity * x.UnitPriceMinor);
        var openMinor = lines.Sum(x => x.OpenQuantity * x.UnitPriceMinor);
        await tx.CommitAsync();
        return Ok(new { legalEntityId, warehouseId, currency, snapshotAt = snapshot.UtcDateTime.ToString("O"), timezone = "UTC", definitionVersion = Definition,
            totalOrders = orders.Count, openOrders = active.Length, openExceptions = exceptions,
            orderedMinor = CsvExport.Number(totalMinor), openObligationMinor = CsvExport.Number(openMinor),
            unknownCount = 0, source = "PROCUREMENT_LOCAL", financeApplied = false });
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] string legalEntityId, [FromQuery] string currency = "VND", [FromQuery] string? warehouseId = null)
    {
        actor.RequireLegalEntity(legalEntityId); if (warehouseId is not null) actor.RequireWarehouse(warehouseId);
        if (string.IsNullOrWhiteSpace(currency)) return BadRequest(new { code = "CURRENCY_REQUIRED" });
        var snapshot = DateTimeOffset.UtcNow.UtcDateTime.ToString("O");
        var orders = await db.VisibleOrders(actor).AsNoTracking().Include(x => x.Lines).Where(x => x.LegalEntityId == legalEntityId && x.Currency == currency && (warehouseId == null || x.WarehouseId == warehouseId)).OrderBy(x => x.Code).ToListAsync();
        var csv = new StringBuilder("legalEntityId,warehouseId,poId,poCode,poVersion,status,skuId,uom,orderedQty,acceptedQty,openQty,unitPriceMinor,currency,snapshotAt,definitionVersion\r\n");
        foreach (var order in orders)
        foreach (var line in order.Lines)
        {
            csv.AppendLine(string.Join(',', CsvExport.Text(order.LegalEntityId), CsvExport.Text(order.WarehouseId), CsvExport.Text(order.Id.ToString()), CsvExport.Text(order.Code), order.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), CsvExport.Text(order.Status.ToString()), CsvExport.Text(line.SkuId), CsvExport.Text(line.Uom), CsvExport.Number(line.OrderedQuantity), CsvExport.Number(line.AcceptedQuantity), CsvExport.Number(line.OpenQuantity), line.UnitPriceMinor.ToString(System.Globalization.CultureInfo.InvariantCulture), CsvExport.Text(currency), CsvExport.Text(snapshot), CsvExport.Text(Definition)));
        }
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = legalEntityId, Actor = actor.UserId, Action = "ReportExported", AggregateId = "orders", Detail = System.Text.Json.JsonSerializer.Serialize(new { currency, warehouseId, snapshotAt = snapshot, definitionVersion = Definition, rowCount = orders.Sum(x => x.Lines.Count) }) });
        await db.SaveChangesAsync();
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv; charset=utf-8", "procurement-orders.csv");
    }
}
