using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Security;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController]
public sealed class AdvancesController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet("api/procurement/orders/{id:guid}/advances")]
    public async Task<IActionResult> List(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        if (!await db.VisibleOrders(actor).AnyAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId))) return NotFound();
        var advances = await db.PurchaseAdvances.AsNoTracking().Where(x => x.PurchaseOrderId == id).ToListAsync();
        var ids = advances.Select(x => x.Id).ToArray(); var projections = await db.AdvanceProjections.AsNoTracking().Where(x => ids.Contains(x.PurchaseAdvanceId)).ToListAsync();
        return Ok(advances.Select(x => { var current = projections.Where(p => p.PurchaseAdvanceId == x.Id).MaxBy(p => p.SourceVersion); return new { x.Id, x.Status, x.Version, x.ProposedBy, x.ReviewedBy, x.Reason, x.EvidenceReference, x.Currency, amountMinor = Money(x.AmountMinor), paidMinor = Money(current?.PaidMinor ?? 0), appliedMinor = Money(current?.AppliedMinor ?? 0), unappliedMinor = Money((current?.PaidMinor ?? 0) - (current?.AppliedMinor ?? 0)), sourceVersion = current?.SourceVersion, financeEvidence = current?.EvidenceReference }; }));
    }
    [HttpPost("api/procurement/orders/{id:guid}/advances")]
    public async Task<IActionResult> Propose(Guid id, AdvanceCommand command)
    {
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Ap);
        var scopes = actor.LegalEntities.ToArray(); await using var tx = await CommandTransaction.BeginAsync(db);
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (order is null) return NotFound();
        if (order.Version != command.ExpectedOrderVersion || order.Status is OrderStatus.Draft or OrderStatus.Closed or OrderStatus.Cancelled) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (!order.AllowsAdvance || string.IsNullOrWhiteSpace(order.PaymentTerms)) return UnprocessableEntity(new { code = "ADVANCE_TERMS_NOT_APPROVED" });
        if (command.AmountMinor <= 0 || string.IsNullOrWhiteSpace(command.Reason) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "ADVANCE_EVIDENCE_INVALID" });
        var reserved = (await db.PurchaseAdvances.Where(x => x.PurchaseOrderId == id && x.Status != "Rejected").Select(x => x.AmountMinor).ToListAsync()).Sum(x => (decimal)x);
        if (reserved + command.AmountMinor > order.Lines.Sum(x => x.EffectiveOrderedQuantity * x.UnitPriceMinor)) return Conflict(new { code = "ADVANCE_ORDER_VALUE_EXCEEDED" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        var value = new PurchaseAdvance { PurchaseOrderId = id, AmountMinor = command.AmountMinor, Currency = order.Currency, ProposedBy = actor.UserId, Reason = command.Reason, EvidenceReference = command.EvidenceReference };
        db.PurchaseAdvances.Add(value); order.Version++; Audit(order, value.Id, "AdvanceProposed", command.EvidenceReference);
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { value.Id, value.Status, value.Version, orderVersion = order.Version });
    }
    [HttpPost("api/procurement/advances/{id:guid}/{decision}")]
    public async Task<IActionResult> Review(Guid id, string decision, AdvanceReview command)
    {
        actor.RequireRole(ProcurementRoles.Approver);
        var scopes = actor.LegalEntities.ToArray(); await using var tx = await CommandTransaction.BeginAsync(db);
        var value = await db.PurchaseAdvances.SingleOrDefaultAsync(x => x.Id == id && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId && scopes.Contains(o.LegalEntityId)));
        if (value is null) return NotFound();
        if (value.Version != command.ExpectedVersion || value.Status != "PendingApproval") return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (decision is not ("approve" or "reject") || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "REVIEW_EVIDENCE_REQUIRED" });
        if (decision == "approve" && value.ProposedBy == actor.UserId) return Forbid();
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleAsync(x => x.Id == value.PurchaseOrderId);
        if (decision == "approve" && (!order.AllowsAdvance || order.Status is OrderStatus.Draft or OrderStatus.Cancelled or OrderStatus.Closed)) return Conflict(new { code = "ADVANCE_TERMS_OR_STATE_CHANGED" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        var sourceIds = order.Lines.Where(x => x.PurchaseRequestLineId != null).Select(x => x.PurchaseRequestLineId!.Value).ToArray();
        var requestIds = await db.PurchaseRequestLines.Where(x => sourceIds.Contains(x.Id)).Select(x => x.PurchaseRequestId).Distinct().ToListAsync();
        foreach (var requestId in requestIds) { var snapshot = await db.RequestRevisions.Where(x => x.PurchaseRequestId == requestId).OrderByDescending(x => x.RequestVersion).FirstOrDefaultAsync(); if (snapshot is not null && !string.IsNullOrWhiteSpace(snapshot.RequiredApprovalRole)) actor.RequireRole(snapshot.RequiredApprovalRole); }
        value.Status = decision == "approve" ? "Approved" : "Rejected"; value.ReviewedBy = actor.UserId; value.Version++; order.Version++; Audit(order, id, "Advance" + value.Status, command.EvidenceReference);
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { value.Id, value.Status, value.Version, orderVersion = order.Version, paymentEffect = "NONE" });
    }
    // Proposed Finance adapter transport; this is not a claim that a sibling endpoint exists.
    [Authorize(AuthenticationSchemes = IntegrationAuthenticationHandler.SchemeName, Roles = "Integration"), HttpPost("internal/finance/advance-evidence")]
    public async Task<IActionResult> FinanceEvidence(AdvanceEvidence command)
    {
        if (User.FindFirst("source")?.Value != "FIN" || !actor.LegalEntities.Contains(command.LegalEntityId)) return Forbid();
        await using var tx = await db.Database.BeginTransactionAsync();
        var value = await db.PurchaseAdvances.SingleOrDefaultAsync(x => x.Id == command.AdvanceId && db.PurchaseOrders.Any(o => o.Id == x.PurchaseOrderId && o.LegalEntityId == command.LegalEntityId));
        if (value is null) return NotFound();
        if (value.Status is not ("Approved" or "Settled") || command.Currency != value.Currency || command.PaidMinor < 0 || command.AppliedMinor < 0 || command.AppliedMinor > command.PaidMinor || command.PaidMinor > value.AmountMinor || command.AuthorizationClosed && command.PaidMinor != command.AppliedMinor || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "ADVANCE_FINANCE_EVIDENCE_INVALID" });
        var hash = IdempotencyFilter.Hash(System.Text.Json.JsonSerializer.SerializeToElement(command));
        var prior = await db.AdvanceProjections.SingleOrDefaultAsync(x => x.PurchaseAdvanceId == value.Id && x.SourceVersion == command.SourceVersion);
        if (prior is not null) return prior.PayloadHash == hash ? Ok(new { advanceId = value.Id, sourceVersion = command.SourceVersion, authority = "FINANCE_EVIDENCE" }) : Conflict(new { code = "IDEMPOTENCY_CONFLICT" });
        var latest = await db.AdvanceProjections.Where(x => x.PurchaseAdvanceId == value.Id).OrderByDescending(x => x.SourceVersion).FirstOrDefaultAsync();
        if (command.SourceVersion != (latest?.SourceVersion ?? 0) + 1) return Conflict(new { code = "SOURCE_VERSION_CONFLICT" });
        var order = await db.PurchaseOrders.SingleAsync(x => x.Id == value.PurchaseOrderId);
        db.AdvanceProjections.Add(new AdvanceProjection { PurchaseAdvanceId = value.Id, SourceVersion = command.SourceVersion, PaidMinor = command.PaidMinor, AppliedMinor = command.AppliedMinor, EvidenceReference = command.EvidenceReference, PayloadHash = hash });
        value.Status = command.AuthorizationClosed ? "Settled" : "Approved"; value.Version++; order.Version++;
        if (!command.AuthorizationClosed && order.Status == OrderStatus.Closed) order.Status = OrderStatus.Open;
        if (command.PaidMinor > command.AppliedMinor && order.Status == OrderStatus.Cancelled)
        {
            var reason = "ADVANCE_FINANCE_" + value.Id.ToString("N"); var reference = order.Id.ToString();
            var exception = await db.ExceptionCases.SingleOrDefaultAsync(x => x.LegalEntityId == order.LegalEntityId && x.ReferenceId == reference && x.ReasonCode == reason);
            if (exception is null) db.ExceptionCases.Add(new ExceptionCase { LegalEntityId = order.LegalEntityId, ReferenceId = reference, ReasonCode = reason, Owner = actor.UserId, Evidence = command.EvidenceReference, Status = ExceptionStatus.WaitingExternal });
            else { exception.Status = ExceptionStatus.WaitingExternal; exception.Evidence = command.EvidenceReference; exception.Version++; }
        }
        Audit(order, value.Id, "FinanceAdvanceEvidenceReceived", System.Text.Json.JsonSerializer.Serialize(command));
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { advanceId = value.Id, sourceVersion = command.SourceVersion, authority = "FINANCE_EVIDENCE" });
    }
    private static string Money(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private void Audit(PurchaseOrder order, Guid id, string action, string detail) => db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, AggregateId = id.ToString(), Actor = actor.UserId, Action = action, Detail = detail });
}
public sealed record AdvanceCommand(int ExpectedOrderVersion, long AmountMinor, string Reason, string EvidenceReference);
public sealed record AdvanceReview(int ExpectedVersion, string EvidenceReference);
public sealed record AdvanceEvidence(string LegalEntityId, Guid AdvanceId, int SourceVersion, string Currency, long PaidMinor, long AppliedMinor, string EvidenceReference, bool AuthorizationClosed = false);
