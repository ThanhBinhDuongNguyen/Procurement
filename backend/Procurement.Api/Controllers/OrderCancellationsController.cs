using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/orders")]
public sealed class OrderCancellationsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet("{id:guid}/cancellations")]
    public async Task<IActionResult> List(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        if (!await db.VisibleOrders(actor).AnyAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId))) return NotFound();
        return Ok(await db.OrderCancellations.AsNoTracking().Where(x => x.PurchaseOrderId == id).Select(x => new { x.Id, x.OrderVersion, x.ProposedBy, x.Reason, x.EvidenceReference, x.Status, x.ApprovedBy, x.Version }).ToListAsync());
    }
    [HttpPost("{id:guid}/cancel-open")]
    public async Task<IActionResult> Propose(Guid id, CancelOpenCommand command)
    {
        actor.RequireRole(ProcurementRoles.Buyer);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (order is null) return NotFound();
        if (order.Version != command.ExpectedVersion || order.Status is OrderStatus.Cancelled or OrderStatus.Closed) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Reason) || string.IsNullOrWhiteSpace(command.EvidenceReference) || !Valid(order, command.Lines)) return BadRequest(new { code = "CANCEL_OPEN_INVALID" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        order.Version++;
        var proposal = new OrderCancellation { PurchaseOrderId = id, OrderVersion = order.Version, ProposedBy = actor.UserId, Reason = command.Reason, EvidenceReference = command.EvidenceReference, LinesJson = JsonSerializer.Serialize(command.Lines) };
        db.OrderCancellations.Add(proposal); Audit(order, proposal.Id, "CancellationProposed", proposal.LinesJson);
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { proposal.Id, proposal.Version, proposal.Status, orderVersion = order.Version });
    }
    [HttpPost("cancellations/{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, CancellationApproval command)
    {
        actor.RequireRole(ProcurementRoles.Approver);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var proposal = await db.OrderCancellations.SingleOrDefaultAsync(x => x.Id == id && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId && scopes.Contains(o.LegalEntityId)));
        if (proposal is null) return NotFound();
        if (proposal.ProposedBy == actor.UserId) return Forbid();
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleAsync(x => x.Id == proposal.PurchaseOrderId);
        if (proposal.Version != command.ExpectedVersion || proposal.Status != "PendingApproval" || order.Version != proposal.OrderVersion || order.Status is OrderStatus.Cancelled or OrderStatus.Closed) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "APPROVAL_EVIDENCE_REQUIRED" });
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == order.LegalEntityId && x.WarehouseId == order.WarehouseId);
        if (order.Lines.Any(x => x.ReturnedAcceptedQuantity > 0)) return Conflict(new { code = "RETURN_OBLIGATION_REVIEW_REQUIRED" });
        if (await AdvanceObligations.UnappliedAsync(db, order.Id) > 0) return Conflict(new { code = "ADVANCE_UNAPPLIED" });
        if (await db.PurchaseAdvances.AnyAsync(x => x.PurchaseOrderId == order.Id && (x.Status == "PendingApproval" || x.Status == "Approved"))) return Conflict(new { code = "ADVANCE_RECONCILIATION_REQUIRED" });
        if (authority?.Mode == "Connected") return Conflict(new { code = "WMS_CANCELLATION_CONTRACT_REQUIRED" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        var messages = await db.OutboxMessages.Where(x => x.LegalEntityId == order.LegalEntityId && x.ContractId == "H01" && x.BusinessKey.StartsWith(order.Id.ToString() + ":")).ToListAsync();
        if (messages.Any(x => x.Attempts > 0 || x.LeaseUntilTicks > DateTime.UtcNow.Ticks)) return Conflict(new { code = "WMS_CANCELLATION_CONTRACT_REQUIRED" });
        var lines = JsonSerializer.Deserialize<CancelOpenLine[]>(proposal.LinesJson)!;
        if (!Valid(order, lines)) return Conflict(new { code = "OPEN_QUANTITY_CHANGED" });
        foreach (var input in lines)
        {
            var line = order.Lines.Single(x => x.Id == input.PurchaseOrderLineId);
            var amount = input.Quantity * line.UnitPriceMinor;
            if (amount != decimal.Truncate(amount) || amount > long.MaxValue) return Conflict(new { code = "CANCELLATION_AMOUNT_INVALID" });
            if (line.PurchaseRequestLineId is not null)
            {
                var source = await db.PurchaseRequestLines.SingleAsync(x => x.Id == line.PurchaseRequestLineId);
                var commitment = await db.BudgetCommitments.SingleOrDefaultAsync(x => x.PurchaseRequestId == source.PurchaseRequestId);
                if (commitment is not null)
                {
                    var budget = await db.BudgetPolicies.SingleAsync(x => x.Id == commitment.BudgetPolicyId);
                    if (commitment.ReleasedMinor + amount > commitment.AmountMinor || budget.CommittedMinor < amount) return Conflict(new { code = "COMMITMENT_RECONCILIATION_REQUIRED" });
                    commitment.ReleasedMinor += (long)amount; budget.CommittedMinor -= (long)amount; budget.Version++;
                }
                var request = await db.PurchaseRequests.SingleAsync(x => x.Id == source.PurchaseRequestId); request.Version++;
            }
            line.CancelledQuantity += input.Quantity;
        }
        // An undispatched H01 must not later recreate the cancelled open obligation remotely.
        foreach (var message in messages) { message.DeliveryStatus = "Cancelled"; message.Version++; }
        order.Version++; order.Status = order.Lines.All(x => x.EffectiveOrderedQuantity == 0) ? OrderStatus.Cancelled : order.Lines.All(x => x.OpenQuantity == 0) ? OrderStatus.Open : order.Status;
        proposal.Status = "Approved"; proposal.ApprovedBy = actor.UserId; proposal.Version++;
        Audit(order, id, "OpenQuantityCancelled", JsonSerializer.Serialize(new { proposal.Reason, command.EvidenceReference, lines }));
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { proposal.Id, proposal.Version, proposal.Status, orderVersion = order.Version });
    }
    private static bool Valid(PurchaseOrder order, IReadOnlyList<CancelOpenLine> lines) => lines.Count > 0 && lines.Select(x => x.PurchaseOrderLineId).Distinct().Count() == lines.Count && lines.All(x => x.Quantity > 0 && order.Lines.Any(l => l.Id == x.PurchaseOrderLineId && l.OpenQuantity >= x.Quantity));
    private void Audit(PurchaseOrder order, Guid id, string action, string detail) => db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, AggregateId = id.ToString(), Actor = actor.UserId, Action = action, Detail = detail });
}
public sealed record CancelOpenCommand(int ExpectedVersion, string Reason, string EvidenceReference, IReadOnlyList<CancelOpenLine> Lines);
public sealed record CancellationApproval(int ExpectedVersion, string EvidenceReference);
