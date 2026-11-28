using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/receipts")]
public sealed class ReceiptCorrectionsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet("{id:guid}/corrections")]
    public async Task<IActionResult> List(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        if (!await db.Receipts.AnyAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId))) return NotFound();
        var rows = await db.ReceiptCorrections.AsNoTracking().Where(x => x.OriginalReceiptId == id).ToListAsync();
        return Ok(rows.Select(x => new { x.Id, x.OrderVersion, x.Status, x.Version, x.ProposedBy, x.Reason, x.EvidenceReference, x.ReplacementReceiptId, x.ReplacementGrnId, x.ReplacementQcId, x.ReviewedBy, x.AppliedAtUtc, lines = JsonSerializer.Deserialize<QcLine[]>(x.LinesJson) }));
    }
    [HttpPost("{id:guid}/corrections")]
    public async Task<IActionResult> Propose(Guid id, CorrectionCommand command)
    {
        actor.RequireRole(ProcurementRoles.WarehouseQc);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var receipt = await db.Receipts.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (receipt is null) return NotFound();
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleAsync(x => x.Id == receipt.PurchaseOrderId);
        if (order.Version != command.ExpectedOrderVersion || receipt.Status != ReceiptStatus.QcConfirmed || order.Status is OrderStatus.Closed or OrderStatus.Cancelled) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (new[] { command.Reason, command.EvidenceReference, command.GrnId, command.QcId }.Any(string.IsNullOrWhiteSpace) || !Valid(receipt, order, command.Lines)) return BadRequest(new { code = "CORRECTION_INVALID" });
        if (await db.Receipts.AnyAsync(x => x.LegalEntityId == receipt.LegalEntityId && x.GrnId == command.GrnId && x.QcId == command.QcId)) return Conflict(new { code = "CORRECTION_ID_ALREADY_USED" });
        var serialError = await ValidateSerials(receipt, order, command.Lines); if (serialError is not null) return serialError;
        var guard = await Guard(receipt, order); if (guard is not null) return guard;
        order.Version++;
        var value = new ReceiptCorrection { OriginalReceiptId = id, OrderVersion = order.Version, ProposedBy = actor.UserId, Reason = command.Reason, EvidenceReference = command.EvidenceReference, ReplacementGrnId = command.GrnId, ReplacementQcId = command.QcId, LinesJson = JsonSerializer.Serialize(command.Lines) };
        db.ReceiptCorrections.Add(value); Audit(order, value.Id, "ReceiptCorrectionProposed", value.LinesJson);
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { value.Id, value.Version, value.Status, orderVersion = order.Version });
    }
    [HttpPost("corrections/{id:guid}/{decision}")]
    public async Task<IActionResult> Review(Guid id, string decision, CorrectionReview command)
    {
        actor.RequireRole(ProcurementRoles.Approver);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var value = await db.ReceiptCorrections.SingleOrDefaultAsync(x => x.Id == id && db.Receipts.Any(r => r.Id == x.OriginalReceiptId && scopes.Contains(r.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == r.PurchaseOrderId)));
        if (value is null) return NotFound();
        if (value.Version != command.ExpectedVersion || value.Status != "PendingApproval") return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.EvidenceReference) || decision is not ("approve" or "reject")) return BadRequest(new { code = "REVIEW_EVIDENCE_REQUIRED" });
        var receipt = await db.Receipts.Include(x => x.Lines).SingleAsync(x => x.Id == value.OriginalReceiptId);
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleAsync(x => x.Id == receipt.PurchaseOrderId);
        if (decision == "approve")
        {
            if (value.ProposedBy == actor.UserId) return Forbid();
            if (order.Version != value.OrderVersion || receipt.Status != ReceiptStatus.QcConfirmed || order.Status is OrderStatus.Closed or OrderStatus.Cancelled) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
            var guard = await Guard(receipt, order); if (guard is not null) return guard;
            var lines = JsonSerializer.Deserialize<QcLine[]>(value.LinesJson)!;
            if (!Valid(receipt, order, lines)) return Conflict(new { code = "CORRECTION_SOURCE_CHANGED" });
            var serialError = await ValidateSerials(receipt, order, lines); if (serialError is not null) return serialError;
            var originalLineIds = receipt.Lines.Select(x => x.Id).ToArray();
            var oldSerials = await db.ReceiptSerials.Where(x => originalLineIds.Contains(x.ReceiptLineId) && x.IsActive).ToListAsync();
            ReceiptSerialEvidence.Deactivate(db, oldSerials, null, value.Id, actor.UserId, command.EvidenceReference);
            // Release active unique keys before adding replacement associations, inside the same transaction.
            if (oldSerials.Count > 0) await db.SaveChangesAsync();
            var replacement = new Receipt { LegalEntityId = receipt.LegalEntityId, PurchaseOrderId = order.Id, GrnId = value.ReplacementGrnId, QcId = value.ReplacementQcId, Status = ReceiptStatus.QcConfirmed };
            foreach (var input in lines)
            {
                var original = receipt.Lines.Single(x => x.PurchaseOrderLineId == input.PurchaseOrderLineId); var po = order.Lines.Single(x => x.Id == input.PurchaseOrderLineId);
                po.AcceptedQuantity += input.Accepted - original.AcceptedQuantity; po.RejectedQuantity += input.Rejected - original.RejectedQuantity;
                original.Superseded = true;
                var replacementLine = new ReceiptLine { ReceiptId = replacement.Id, PurchaseOrderLineId = po.Id, CountedQuantity = input.Counted, AcceptedQuantity = input.Accepted, RejectedQuantity = input.Rejected, EvidenceReference = input.EvidenceReference, ReturnedAcceptedQuantity = original.ReturnedAcceptedQuantity, ReturnedRejectedQuantity = original.ReturnedRejectedQuantity };
                replacement.Lines.Add(replacementLine);
                foreach (var serial in input.Serials ?? []) db.ReceiptSerials.Add(new ReceiptSerial { ReceiptLineId = replacementLine.Id, LegalEntityId = order.LegalEntityId, SkuId = po.SkuId, Value = serial });
            }
            db.Receipts.Add(replacement); receipt.Status = ReceiptStatus.Corrected; value.ReplacementReceiptId = replacement.Id; value.AppliedAtUtc = DateTimeOffset.UtcNow;
            order.Status = order.Lines.All(x => x.OpenQuantity == 0) ? OrderStatus.Open : OrderStatus.PartiallyReceived;
            if (await db.SupplierInvoices.AnyAsync(x => x.PurchaseOrderId == order.Id)) db.ExceptionCases.Add(new ExceptionCase { LegalEntityId = order.LegalEntityId, ReferenceId = order.Id.ToString(), ReasonCode = "CORRECTION_FINANCE_" + id.ToString("N"), Owner = actor.UserId, Evidence = command.EvidenceReference, Status = ExceptionStatus.WaitingExternal });
        }
        value.Status = decision == "approve" ? "Applied" : "Rejected"; value.ReviewedBy = actor.UserId; value.Version++; order.Version++;
        Audit(order, id, "ReceiptCorrection" + value.Status, JsonSerializer.Serialize(new { value.OriginalReceiptId, value.ReplacementReceiptId, value.Reason, command.EvidenceReference }));
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { value.Id, value.Version, value.Status, value.ReplacementReceiptId, orderVersion = order.Version });
    }
    private async Task<IActionResult?> Guard(Receipt receipt, PurchaseOrder order)
    {
        var poLineIds = receipt.Lines.Select(x => x.PurchaseOrderLineId).ToArray();
        if (await db.VendorDefectCases.AnyAsync(x => x.PurchaseOrderLineId != null && poLineIds.Contains(x.PurchaseOrderLineId.Value)) || await db.VendorDefectMappings.AnyAsync(x => poLineIds.Contains(x.PurchaseOrderLineId))) return Conflict(new { code = "VENDOR_CLAIM_RECONCILIATION_REQUIRED" });
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == order.LegalEntityId && x.WarehouseId == order.WarehouseId);
        if (authority?.Mode == "Connected") return Conflict(new { code = "WMS_CORRECTION_CONTRACT_REQUIRED" });
        var ids = receipt.Lines.Select(x => x.Id).ToArray();
        if (await db.SupplierReturns.AnyAsync(x => ids.Contains(x.ReceiptLineId) && x.Status == "Proposed")) return Conflict(new { code = "RETURN_PROPOSAL_REMAINS" });
        return await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId) ? null : Conflict(new { code = "SOURCE_FROZEN" });
    }
    private static bool Valid(Receipt receipt, PurchaseOrder order, IReadOnlyList<QcLine> lines) => lines.Count == receipt.Lines.Count && lines.Select(x => x.PurchaseOrderLineId).Distinct().Count() == lines.Count && lines.All(input =>
        input.Counted > 0 && input.Accepted >= 0 && input.Rejected >= 0 && input.Accepted + input.Rejected <= input.Counted && string.IsNullOrWhiteSpace(input.EvidenceReference) == false &&
        receipt.Lines.Any(r => r.PurchaseOrderLineId == input.PurchaseOrderLineId && input.Accepted >= r.ReturnedAcceptedQuantity && input.Rejected >= r.ReturnedRejectedQuantity && order.Lines.Any(p => p.Id == input.PurchaseOrderLineId && p.NetAcceptedQuantity - r.AcceptedQuantity + input.Accepted <= p.EffectiveOrderedQuantity)));
    private async Task<IActionResult?> ValidateSerials(Receipt receipt, PurchaseOrder order, IReadOnlyList<QcLine> lines)
    {
        var lineIds = receipt.Lines.Select(x => x.Id).ToArray();
        var error = await ReceiptSerialEvidence.ValidateAsync(db, order.LegalEntityId, lines.Select(x => (order.Lines.Single(p => p.Id == x.PurchaseOrderLineId), x.Accepted - receipt.Lines.Single(r => r.PurchaseOrderLineId == x.PurchaseOrderLineId).ReturnedAcceptedQuantity, x.Serials ?? (IReadOnlyList<string>)Array.Empty<string>())).ToArray(), lineIds);
        if (error is not null) return error == "SERIAL_ALREADY_RECEIVED" ? Conflict(new { code = error }) : UnprocessableEntity(new { code = error });
        var historyIds = await ReceiptSerialEvidence.CorrectionHistoryLineIdsAsync(db, receipt);
        var returned = await db.ReceiptSerials.Where(x => historyIds.Contains(x.ReceiptLineId) && db.SerialDeactivations.Any(d => d.ReceiptSerialId == x.Id && d.SupplierReturnId != null)).Select(x => new { x.SkuId, x.Value }).ToListAsync();
        if (lines.Any(x => returned.Any(s => s.SkuId == order.Lines.Single(p => p.Id == x.PurchaseOrderLineId).SkuId && (x.Serials ?? []).Contains(s.Value)))) return Conflict(new { code = "RETURNED_SERIAL_REQUIRES_NEW_RECEIPT" });
        return null;
    }
    private void Audit(PurchaseOrder order, Guid id, string action, string detail) => db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, Actor = actor.UserId, AggregateId = id.ToString(), Action = action, Detail = detail });
}
public sealed record CorrectionCommand(int ExpectedOrderVersion, string GrnId, string QcId, string Reason, string EvidenceReference, IReadOnlyList<QcLine> Lines);
public sealed record CorrectionReview(int ExpectedVersion, string EvidenceReference);
