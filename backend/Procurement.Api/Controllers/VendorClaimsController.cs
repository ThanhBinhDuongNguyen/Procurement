using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement")]
public sealed class VendorClaimsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet("vendor-defects")]
    public async Task<IActionResult> Defects([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        var items = await db.VendorDefectCases.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId && (actor.Warehouses.Contains("*") || db.PurchaseOrderLines.Any(l => l.Id == x.PurchaseOrderLineId && db.VisibleOrders(actor).Any(o => o.Id == l.PurchaseOrderId)) || db.VendorDefectMappings.Any(m => m.VendorDefectCaseId == x.Id && db.PurchaseOrderLines.Any(l => l.Id == m.PurchaseOrderLineId && db.VisibleOrders(actor).Any(o => o.Id == l.PurchaseOrderId))))).OrderBy(x => x.RmaId).ThenBy(x => x.QcId).ToListAsync();
        var result = new List<object>();
        foreach (var item in items)
        {
            var mapping = await db.VendorDefectMappings.AsNoTracking().SingleOrDefaultAsync(x => x.VendorDefectCaseId == item.Id);
            var lineId = item.PurchaseOrderLineId ?? mapping?.PurchaseOrderLineId;
            var line = await db.PurchaseOrderLines.AsNoTracking().SingleOrDefaultAsync(x => x.Id == lineId);
            var order = line is null ? null : await db.PurchaseOrders.AsNoTracking().SingleAsync(x => x.Id == line.PurchaseOrderId);
            var reference = item.Id.ToString();
            var credits = await db.VendorAdjustments.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId && x.SourceCaseId == reference && x.Status == "APPLIED").Select(x => new { x.Id, x.MemoId, x.AmountMinor, x.PayableEvidenceId }).ToListAsync();
            var applied = credits.Sum(x => (decimal)x.AmountMinor); var amount = line is null ? 0 : item.Quantity * line.UnitPriceMinor;
            var exceptions = await db.ExceptionCases.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId && x.ReferenceId == reference).Select(x => new { x.Id, x.Status, x.Version }).ToListAsync();
            var status = line is null ? item.Status : amount > 0 && applied >= amount ? exceptions.Any(x => x.Status != ExceptionStatus.Closed) ? "FinanciallySettledPendingReview" : "ResolvedByCredit" : "OpenVendorClaim";
            result.Add(new { item.Id, item.RmaId, item.QcId, originalStatus = item.Status, status, purchaseOrderLineId = lineId, purchaseOrderId = order?.Id, purchaseOrderCode = order?.Code, warehouseId = order?.WarehouseId, currency = order?.Currency, quantity = Decimal(item.Quantity), obligationMinor = Decimal(amount), appliedMinor = Decimal(applied), item.EvidenceReference, item.OccurredAtUtc, item.RecordedAtUtc, mapping = mapping is null ? null : new { mapping.Id, mapping.MappedBy, mapping.EvidenceReference, mapping.RecordedAtUtc }, credits = credits.Select(x => new { x.Id, x.MemoId, amountMinor = x.AmountMinor.ToString(CultureInfo.InvariantCulture), x.PayableEvidenceId }), exceptions });
        }
        return Ok(result);
    }

    [HttpPost("claims")]
    public async Task<IActionResult> CreateClaim(ClaimCommand command)
    {
        actor.RequireRole(ProcurementRoles.Buyer);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var line = await db.PurchaseOrderLines.SingleOrDefaultAsync(x => x.Id == command.PurchaseOrderLineId && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId && scopes.Contains(o.LegalEntityId)));
        if (line is null) return NotFound();
        var order = await db.VisibleOrders(actor).SingleAsync(x => x.Id == line.PurchaseOrderId);
        if (order.Version != command.ExpectedOrderVersion) return Conflict(new { code = "VERSION_CONFLICT" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        if (order.Status is OrderStatus.Draft or OrderStatus.Cancelled or OrderStatus.Closed || line.OpenQuantity <= 0) return Conflict(new { code = "NO_OPEN_OBLIGATION" });
        if (string.IsNullOrWhiteSpace(command.ReasonCode) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "EVIDENCE_REQUIRED" });
        var claim = new ReplacementClaim { LegalEntityId = order.LegalEntityId, PurchaseOrderLineId = line.Id, ReasonCode = command.ReasonCode.Trim().ToUpperInvariant(), EvidenceReference = command.EvidenceReference, CreatedBy = actor.UserId };
        db.ReplacementClaims.Add(claim); order.Version++;
        Audit(order.LegalEntityId, claim.Id, "ReplacementClaimOpened", command.EvidenceReference);
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { claim.Id, claim.Status, claim.Version, openQty = Decimal(line.OpenQuantity) });
    }

    [HttpGet("claims")]
    public async Task<IActionResult> Claims([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        var claims = await db.ReplacementClaims.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId && db.PurchaseOrderLines.Any(l => l.Id == x.PurchaseOrderLineId && db.VisibleOrders(actor).Any(o => o.Id == l.PurchaseOrderId))).ToListAsync();
        var ids = claims.Select(x => x.PurchaseOrderLineId).ToArray();
        var lines = await db.PurchaseOrderLines.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        return Ok(claims.Select(x => new { x.Id, x.PurchaseOrderLineId, x.ReasonCode, x.EvidenceReference, x.SupplierEtaUtc, x.Version, status = lines[x.PurchaseOrderLineId].OpenQuantity == 0 ? "Fulfilled" : x.Status, openQty = Decimal(lines[x.PurchaseOrderLineId].OpenQuantity) }));
    }

    [HttpPost("supplier-returns")]
    public async Task<IActionResult> ProposeReturn(ReturnCommand command)
    {
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.WarehouseQc);
        var scopes = actor.LegalEntities.ToArray();
        if (command.Quantity <= 0 || string.IsNullOrWhiteSpace(command.ReasonCode) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "RETURN_INVALID" });
        await using var tx = await CommandTransaction.BeginAsync(db);
        var line = await db.ReceiptLines.SingleOrDefaultAsync(x => x.Id == command.ReceiptLineId && db.Receipts.Any(r => r.Id == x.ReceiptId && scopes.Contains(r.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == r.PurchaseOrderId)));
        if (line is null) return NotFound();
        var receipt = await db.Receipts.SingleAsync(x => x.Id == line.ReceiptId);
        var order = await db.VisibleOrders(actor).SingleAsync(x => x.Id == receipt.PurchaseOrderId);
        if (order.Version != command.ExpectedOrderVersion) return Conflict(new { code = "VERSION_CONFLICT" });
        if (receipt.Status != ReceiptStatus.QcConfirmed) return Conflict(new { code = "QC_REQUIRED" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        var pending = (await db.SupplierReturns.Where(x => x.ReceiptLineId == line.Id && x.Status == "Proposed").Select(x => x.Quantity).ToListAsync()).Sum();
        if (pending + command.Quantity > line.EligibleAcceptedQuantity + line.RejectedQuantity - line.ReturnedRejectedQuantity) return Conflict(new { code = "RETURN_QUANTITY_EXCEEDED" });
        var value = new SupplierReturn { LegalEntityId = receipt.LegalEntityId, ReceiptLineId = line.Id, Quantity = command.Quantity, ReasonCode = command.ReasonCode, EvidenceReference = command.EvidenceReference, CreatedBy = actor.UserId };
        db.SupplierReturns.Add(value); order.Version++;
        Audit(receipt.LegalEntityId, value.Id, "SupplierReturnProposed", command.EvidenceReference);
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { value.Id, value.Status, value.Version, quantity = Decimal(value.Quantity), stockEffect = "NONE" });
    }
    [HttpGet("supplier-returns")]
    public async Task<IActionResult> Returns([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        var items = await db.SupplierReturns.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId && db.ReceiptLines.Any(l => l.Id == x.ReceiptLineId && db.Receipts.Any(r => r.Id == l.ReceiptId && db.VisibleOrders(actor).Any(o => o.Id == r.PurchaseOrderId)))).ToListAsync();
        var ids = items.Select(x => x.Id).ToArray();
        var serials = await (from d in db.SerialDeactivations.AsNoTracking() join s in db.ReceiptSerials.AsNoTracking() on d.ReceiptSerialId equals s.Id where d.SupplierReturnId != null && ids.Contains(d.SupplierReturnId.Value) select new { d.SupplierReturnId, s.Value }).ToListAsync();
        return Ok(items.Select(x => new { x.Id, x.ReceiptLineId, quantity = Decimal(x.Quantity), x.ReasonCode, x.EvidenceReference, x.Status, x.Version, returnedAcceptedQuantity = Decimal(x.ReturnedAcceptedQuantity), returnedRejectedQuantity = Decimal(x.ReturnedRejectedQuantity), x.PhysicalEvidenceReference, x.CompletedBy, x.CompletedAtUtc, acceptedSerials = serials.Where(s => s.SupplierReturnId == x.Id).Select(s => s.Value).ToArray(), stockEffect = "NONE" }));
    }
    [HttpPost("supplier-returns/{id:guid}/cancel")]
    public async Task<IActionResult> CancelReturn(Guid id, ReturnCancellation command)
    {
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.WarehouseQc);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var item = await db.SupplierReturns.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.ReceiptLines.Any(l => l.Id == x.ReceiptLineId && db.Receipts.Any(r => r.Id == l.ReceiptId && db.VisibleOrders(actor).Any(o => o.Id == r.PurchaseOrderId)))); if (item is null) return NotFound();
        var receiptId = await db.ReceiptLines.Where(x => x.Id == item.ReceiptLineId).Select(x => x.ReceiptId).SingleAsync();
        var order = await db.VisibleOrders(actor).SingleAsync(x => db.Receipts.Any(r => r.Id == receiptId && r.PurchaseOrderId == x.Id));
        if (item.Version != command.ExpectedVersion || order.Version != command.ExpectedOrderVersion || item.Status != "Proposed") return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Reason) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "CANCELLATION_EVIDENCE_REQUIRED" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        item.Status = "Cancelled"; item.Version++; order.Version++;
        Audit(order.LegalEntityId, id, "SupplierReturnProposalCancelled", System.Text.Json.JsonSerializer.Serialize(command));
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { item.Id, item.Status, item.Version, orderVersion = order.Version, stockEffect = "NONE" });
    }
    [HttpPost("supplier-returns/{id:guid}/complete")]
    public async Task<IActionResult> CompleteReturn(Guid id, ReturnCompletion command)
    {
        actor.RequireRole(ProcurementRoles.WarehouseQc);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var value = await db.SupplierReturns.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.ReceiptLines.Any(l => l.Id == x.ReceiptLineId && db.Receipts.Any(r => r.Id == l.ReceiptId && db.VisibleOrders(actor).Any(o => o.Id == r.PurchaseOrderId))));
        if (value is null) return NotFound();
        var receiptLine = await db.ReceiptLines.SingleAsync(x => x.Id == value.ReceiptLineId);
        var poLine = await db.PurchaseOrderLines.SingleAsync(x => x.Id == receiptLine.PurchaseOrderLineId);
        if (receiptLine.Superseded) return Conflict(new { code = "CORRECTED_RECEIPT_REVIEW_REQUIRED" });
        var order = await db.VisibleOrders(actor).SingleAsync(x => x.Id == poLine.PurchaseOrderId);
        if (value.Version != command.ExpectedVersion || order.Version != command.ExpectedOrderVersion || value.Status != "Proposed" || order.Status is OrderStatus.Cancelled or OrderStatus.Closed) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.EvidenceReference) || command.AcceptedQuantity < 0 || command.RejectedQuantity < 0 || command.AcceptedQuantity + command.RejectedQuantity != value.Quantity) return BadRequest(new { code = "RETURN_PHYSICAL_EVIDENCE_INVALID" });
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == order.LegalEntityId && x.WarehouseId == order.WarehouseId);
        if (authority?.Mode == "Connected") return Conflict(new { code = "WMS_RETURN_OUTCOME_CONTRACT_REQUIRED" });
        var serialValues = command.AcceptedSerials ?? [];
        var activeSerials = await db.ReceiptSerials.Where(x => x.ReceiptLineId == receiptLine.Id && x.IsActive).ToListAsync();
        if (serialValues.Any(string.IsNullOrWhiteSpace) || serialValues.Distinct(StringComparer.Ordinal).Count() != serialValues.Count || serialValues.Any(x => !activeSerials.Any(s => s.Value == x)) || (poLine.SerialRequired || activeSerials.Count > 0 || serialValues.Count > 0) && (command.AcceptedQuantity != decimal.Truncate(command.AcceptedQuantity) || serialValues.Count != command.AcceptedQuantity)) return UnprocessableEntity(new { code = "RETURN_SERIAL_EVIDENCE_INVALID" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        if (receiptLine.ReturnedAcceptedQuantity + command.AcceptedQuantity > receiptLine.AcceptedQuantity || receiptLine.ReturnedRejectedQuantity + command.RejectedQuantity > receiptLine.RejectedQuantity) return Conflict(new { code = "RETURN_QUANTITY_EXCEEDED" });
        ReceiptSerialEvidence.Deactivate(db, activeSerials.Where(x => serialValues.Contains(x.Value)), value.Id, null, actor.UserId, command.EvidenceReference);
        receiptLine.ReturnedAcceptedQuantity += command.AcceptedQuantity; receiptLine.ReturnedRejectedQuantity += command.RejectedQuantity;
        poLine.ReturnedAcceptedQuantity += command.AcceptedQuantity; order.Version++;
        if (poLine.OpenQuantity > 0) order.Status = OrderStatus.PartiallyReceived;
        value.ReturnedAcceptedQuantity = command.AcceptedQuantity; value.ReturnedRejectedQuantity = command.RejectedQuantity; value.PhysicalEvidenceReference = command.EvidenceReference; value.CompletedBy = actor.UserId; value.CompletedAtUtc = DateTimeOffset.UtcNow; value.Status = "Completed"; value.Version++;
        if (command.AcceptedQuantity > 0 && await db.SupplierInvoices.AnyAsync(x => x.PurchaseOrderId == order.Id))
            db.ExceptionCases.Add(new ExceptionCase { LegalEntityId = order.LegalEntityId, ReferenceId = order.Id.ToString(), ReasonCode = "RETURN_FINANCE_" + id.ToString("N"), Owner = actor.UserId, Evidence = command.EvidenceReference, Status = ExceptionStatus.WaitingExternal });
        Audit(order.LegalEntityId, id, "SupplierReturnPhysicallyRecorded", System.Text.Json.JsonSerializer.Serialize(new { command, stockEffect = "NONE", value.CompletedAtUtc }));
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { value.Id, value.Status, value.Version, orderVersion = order.Version, openQty = Decimal(poLine.OpenQuantity), stockEffect = "NONE" });
    }
    [HttpPost("claims/{id:guid}/eta")]
    public async Task<IActionResult> Eta(Guid id, ClaimEtaCommand command)
    {
        actor.RequireRole(ProcurementRoles.Buyer);
        var scopes = actor.LegalEntities.ToArray();
        var claim = await db.ReplacementClaims.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.PurchaseOrderLines.Any(l => l.Id == x.PurchaseOrderLineId && db.VisibleOrders(actor).Any(o => o.Id == l.PurchaseOrderId)));
        if (claim is null) return NotFound();
        if (claim.Version != command.ExpectedVersion || claim.Status != "Open") return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (command.SupplierEtaUtc <= DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "ETA_EVIDENCE_INVALID" });
        var order = await db.VisibleOrders(actor).SingleAsync(x => db.PurchaseOrderLines.Any(line => line.Id == claim.PurchaseOrderLineId && line.PurchaseOrderId == x.Id));
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        claim.SupplierEtaUtc = command.SupplierEtaUtc; claim.Version++; order.Version++;
        Audit(claim.LegalEntityId, claim.Id, "SupplierEtaRecorded", command.EvidenceReference);
        await db.SaveChangesAsync(); return Ok(new { claim.Id, claim.Version, claim.SupplierEtaUtc });
    }
    private static string Decimal(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);
    private void Audit(string scope, Guid id, string action, string evidence) => db.AuditEvents.Add(new AuditEvent { LegalEntityId = scope, AggregateId = id.ToString(), Actor = actor.UserId, Action = action, Detail = evidence });
}
public sealed record ClaimCommand(Guid PurchaseOrderLineId, int ExpectedOrderVersion, string ReasonCode, string EvidenceReference);
public sealed record ReturnCommand(Guid ReceiptLineId, int ExpectedOrderVersion, decimal Quantity, string ReasonCode, string EvidenceReference);
public sealed record ClaimEtaCommand(int ExpectedVersion, DateTimeOffset SupplierEtaUtc, string EvidenceReference);
public sealed record ReturnCompletion(int ExpectedVersion, int ExpectedOrderVersion, decimal AcceptedQuantity, decimal RejectedQuantity, string EvidenceReference, IReadOnlyList<string>? AcceptedSerials = null);
public sealed record ReturnCancellation(int ExpectedVersion, int ExpectedOrderVersion, string Reason, string EvidenceReference);
