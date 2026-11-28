using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/catalog")]
public sealed class CatalogController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        var items = await db.CatalogItems.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId).OrderBy(x => x.SkuId).Take(1000).ToListAsync();
        return Ok(items.Select(x => new { x.Id, x.SkuId, x.Name, x.Uom, quantityStep = x.QuantityStep.ToString("G29", CultureInfo.InvariantCulture), x.Purchasable, x.SerialRequired, x.Version }));
    }
    [HttpPost]
    public async Task<IActionResult> Create(CatalogCommand command)
    {
        actor.RequireRole(ProcurementRoles.Admin); actor.RequireLegalEntity(command.LegalEntityId);
        if (string.IsNullOrWhiteSpace(command.SkuId) || string.IsNullOrWhiteSpace(command.Name) || string.IsNullOrWhiteSpace(command.Uom) || !decimal.TryParse(command.QuantityStep, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var step) || step <= 0) return BadRequest(new { code = "CATALOG_INVALID" });
        var item = new CatalogItem { LegalEntityId = command.LegalEntityId, SkuId = command.SkuId.Trim(), Name = command.Name.Trim(), Uom = command.Uom.Trim(), QuantityStep = step, SerialRequired = command.SerialRequired };
        db.CatalogItems.Add(item);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, AggregateId = item.Id.ToString(), Action = "LocalCatalogCreated", Detail = item.SkuId });
        await db.SaveChangesAsync(); return Ok(new { item.Id, item.SkuId, item.Version });
    }
    [HttpPost("{id:guid}/purchasable")]
    public async Task<IActionResult> Change(Guid id, CatalogStatusCommand command)
    {
        actor.RequireRole(ProcurementRoles.Admin); var scopes = actor.LegalEntities.ToArray();
        var item = await db.CatalogItems.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        if (item.Version != command.ExpectedVersion) return Conflict(new { code = "VERSION_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Reason)) return BadRequest(new { code = "REASON_REQUIRED" });
        item.Purchasable = command.Purchasable; item.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, AggregateId = item.Id.ToString(), Action = "CatalogPurchasableChanged", Detail = command.Reason });
        await db.SaveChangesAsync(); return Ok(new { item.Id, item.Purchasable, item.Version });
    }
}
public sealed record CatalogCommand(string LegalEntityId, string SkuId, string Name, string Uom, string QuantityStep, bool SerialRequired);
public sealed record CatalogStatusCommand(int ExpectedVersion, bool Purchasable, string Reason);
