using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/outbox")]
public sealed class OutboxController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId); actor.RequireRole(ProcurementRoles.Admin, ProcurementRoles.Buyer);
        var orderIds = (await db.VisibleOrders(actor).AsNoTracking().Select(x => x.Id).ToListAsync()).Select(x => x.ToString() + ":").ToArray();
        var messages = await db.OutboxMessages.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId).OrderByDescending(x => x.OccurredAtUtc).Select(x => new { x.Id, x.ContractId, x.BusinessKey, x.DeliveryStatus, x.Attempts, x.LastErrorCode, x.PublishedAtUtc, x.Version }).ToListAsync();
        return Ok(messages.Where(x => actor.Warehouses.Contains("*") || orderIds.Any(prefix => x.BusinessKey.StartsWith(prefix, StringComparison.Ordinal))).Take(100));
    }
}
