using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/orders")]
public sealed class OrderAmendmentsController(ProcurementDbContext db, ICurrentActor actor, IConfiguration? configuration = null) : ControllerBase
{
    [HttpGet("{id:guid}/amendments")]
    public async Task<IActionResult> List(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        if (!await db.VisibleOrders(actor).AnyAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId))) return NotFound();
        var rows = await db.OrderAmendments.AsNoTracking().Where(x => x.PurchaseOrderId == id).ToListAsync();
        var sourceIds = rows.SelectMany(x => JsonSerializer.Deserialize<AmendmentCommand>(x.ReplacementJson)!.Lines.Select(l => l.PurchaseRequestLineId)).Distinct().ToArray();
        var sources = await db.PurchaseRequestLines.AsNoTracking().Where(x => sourceIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        return Ok(rows.Select(x =>
        {
            var before = JsonSerializer.Deserialize<JsonElement>(x.OriginalSnapshotJson); var after = JsonSerializer.Deserialize<AmendmentCommand>(x.ReplacementJson)!;
            return new { x.Id, x.OrderVersion, x.ProposedBy, x.Reason, x.EvidenceReference, x.Status, x.ReviewedBy, x.Version,
                original = new { supplierId = before.GetProperty("SupplierId").GetGuid(), paymentTerms = before.GetProperty("PaymentTerms").GetString(), allowsAdvance = before.TryGetProperty("AllowsAdvance", out var advance) && advance.GetBoolean(), lines = before.GetProperty("lines").EnumerateArray().Select(l => new { skuId = l.GetProperty("SkuId").GetString(), uom = l.GetProperty("Uom").GetString(), quantity = l.GetProperty("OrderedQuantity").GetDecimal().ToString("G29", System.Globalization.CultureInfo.InvariantCulture), unitPriceMinor = l.GetProperty("UnitPriceMinor").GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture) }).ToArray() },
                replacement = new { after.SupplierId, after.PaymentTerms, after.AllowsAdvance, lines = after.Lines.Select(l => new { l.PurchaseRequestLineId, sources[l.PurchaseRequestLineId].SkuId, sources[l.PurchaseRequestLineId].Uom, quantity = l.Quantity.ToString("G29", System.Globalization.CultureInfo.InvariantCulture), unitPriceMinor = l.UnitPriceMinor.ToString(System.Globalization.CultureInfo.InvariantCulture) }) } };
        }));
    }
    [HttpPost("{id:guid}/amend")]
    public async Task<IActionResult> Propose(Guid id, AmendmentCommand command)
    {
        actor.RequireRole(ProcurementRoles.Buyer);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (order is null) return NotFound();
        if (order.Version != command.ExpectedVersion || order.Status is OrderStatus.Cancelled or OrderStatus.Closed) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Reason) || string.IsNullOrWhiteSpace(command.EvidenceReference) || string.IsNullOrWhiteSpace(command.PaymentTerms)) return BadRequest(new { code = "AMENDMENT_EVIDENCE_TERMS_REQUIRED" });
        var guard = await Guard(order); if (guard is not null) return guard;
        var validation = await Validate(order, command); if (validation is not null) return validation;
        order.Version++;
        var proposal = new OrderAmendment { PurchaseOrderId = id, OrderVersion = order.Version, ProposedBy = actor.UserId, Reason = command.Reason, EvidenceReference = command.EvidenceReference, ReplacementJson = JsonSerializer.Serialize(command), OriginalSnapshotJson = JsonSerializer.Serialize(new { order.Code, order.SupplierId, order.Currency, order.WarehouseId, order.PaymentTerms, order.AllowsAdvance, order.Status, order.IssuedVersion, lines = order.Lines.Select(x => new { x.Id, x.PurchaseRequestLineId, x.SkuId, x.Uom, x.OrderedQuantity, x.UnitPriceMinor }) }) };
        db.OrderAmendments.Add(proposal); Audit(order, proposal.Id, "OrderAmendmentProposed", proposal.ReplacementJson);
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { proposal.Id, proposal.Version, proposal.Status, orderVersion = order.Version });
    }
    [HttpPost("amendments/{id:guid}/{decision}")]
    public Task<IActionResult> Review(Guid id, string decision, AmendmentReview command) => ReviewCore(id, decision, command, null);

    internal Task<IActionResult> ApplyWarehouseApprovalAsync(WarehousePurchaseApproval approval) =>
        ReviewCore(approval.Change.Id, "approve", new(approval.ReviewVersion, approval.Evidence), approval.Change);

    private async Task<IActionResult> ReviewCore(Guid id, string decision, AmendmentReview command, WarehousePurchaseChange? prepared)
    {
        actor.RequireRole(ProcurementRoles.Approver);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var proposal = await db.OrderAmendments.SingleOrDefaultAsync(x => x.Id == id && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId && scopes.Contains(o.LegalEntityId)));
        if (proposal is null) return NotFound();
        if (proposal.Version != command.ExpectedVersion || proposal.Status != (prepared is null ? "PendingApproval" : ConnectedPurchaseOrders.Waiting)) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.EvidenceReference) || decision is not ("approve" or "reject")) return BadRequest(new { code = "REVIEW_EVIDENCE_REQUIRED" });
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleAsync(x => x.Id == proposal.PurchaseOrderId);
        if (decision == "approve")
        {
            if (proposal.ProposedBy == actor.UserId) return Forbid();
            if (order.Version != proposal.OrderVersion || order.Status is OrderStatus.Cancelled or OrderStatus.Closed) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
            var guard = await Guard(order, prepared is not null); if (guard is not null) return guard;
            var replacement = JsonSerializer.Deserialize<AmendmentCommand>(proposal.ReplacementJson)!;
            var validation = await Validate(order, replacement); if (validation is not null) return validation;
            var originalSourceIds = order.Lines.Where(x => x.PurchaseRequestLineId != null).Select(x => x.PurchaseRequestLineId!.Value).ToArray();
            var sources = await db.PurchaseRequestLines.Where(x => replacement.Lines.Select(l => l.PurchaseRequestLineId).Contains(x.Id) || originalSourceIds.Contains(x.Id)).ToListAsync();
            var catalogIds = sources.Select(x => x.SkuId).Distinct().ToArray();
            var serials = await db.CatalogItems.Where(x => x.LegalEntityId == order.LegalEntityId && catalogIds.Contains(x.SkuId) && x.SerialRequired).Select(x => x.SkuId).ToListAsync();
            var replacementLines = replacement.Lines.Select((x, index) =>
            {
                var source = sources.Single(s => s.Id == x.PurchaseRequestLineId);
                return new PurchaseOrderLine
                {
                    Id = prepared?.Lines[index].LineId ?? Guid.NewGuid(), PurchaseOrderId = order.Id, PurchaseRequestLineId = source.Id,
                    SkuId = source.SkuId, Uom = source.Uom, OrderedQuantity = x.Quantity,
                    UnitPriceMinor = x.UnitPriceMinor, SerialRequired = serials.Contains(source.SkuId)
                };
            }).ToArray();
            if (prepared is null && order.IssuedVersion is int issued && await ConnectedPurchaseOrders.IsConnectedAsync(db, order))
            {
                if (replacementLines.Length > 250 || replacementLines.Any(x => x.Uom != "EA" || !ConnectedPurchaseOrders.IsQuantity(x.OrderedQuantity)))
                    return BadRequest(new { code = "WMS_EA_QUANTITY_REQUIRED" });
                var vendor = await db.Suppliers.Where(x => x.Id == replacement.SupplierId).Select(x => x.Code).SingleAsync();
                var change = new WarehousePurchaseChange(proposal.Id, order.Code, order.LegalEntityId, order.WarehouseId, "amend",
                    issued, order.Version + 1, vendor, replacementLines.Select(x => new WarehousePurchaseLine(
                        x.Id, (int)x.OrderedQuantity, null, x.SkuId, x.SerialRequired)).ToArray());
                proposal.Status = ConnectedPurchaseOrders.Waiting; proposal.ReviewedBy = actor.UserId; proposal.Version++;
                ConnectedPurchaseOrders.Enqueue(db, order, change, actor, proposal.Version, command.EvidenceReference);
                Audit(order, id, "OrderAmendmentWarehouseRequested", command.EvidenceReference);
                await db.SaveChangesAsync(); await tx.CommitAsync();
                return Accepted(new { proposal.Id, proposal.Status, proposal.Version, orderVersion = order.Version });
            }
            if (prepared is not null && (order.IssuedVersion != prepared.ExpectedVersion || order.Version + 1 != prepared.NewVersion ||
                replacementLines.Where((line, index) => line.SkuId != prepared.Lines[index].Sku || line.Uom != "EA" ||
                    line.OrderedQuantity != prepared.Lines[index].Quantity || line.SerialRequired != prepared.Lines[index].SerialRequired).Any()))
                return Conflict(new { code = "WMS_AMENDMENT_SNAPSHOT_CHANGED" });
            foreach (var requestId in sources.Select(x => x.PurchaseRequestId).Distinct())
            {
                var request = await db.PurchaseRequests.SingleAsync(x => x.Id == requestId); request.Version++;
                var commitment = await db.BudgetCommitments.SingleOrDefaultAsync(x => x.PurchaseRequestId == requestId);
                if (commitment is null) continue;
                var budget = await db.BudgetPolicies.SingleAsync(x => x.Id == commitment.BudgetPolicyId);
                var ids = await db.PurchaseRequestLines.Where(x => x.PurchaseRequestId == requestId).Select(x => x.Id).ToArrayAsync();
                var submitted = await db.RequestRevisions.AsNoTracking().Where(x => x.PurchaseRequestId == requestId).OrderByDescending(x => x.RequestVersion).FirstOrDefaultAsync();
                if (submitted is not null && !string.IsNullOrWhiteSpace(submitted.RequiredApprovalRole)) actor.RequireRole(submitted.RequiredApprovalRole);
                if (request.Status == RequestStatus.Cancelled)
                {
                    var other = await db.PurchaseOrderLines.Where(x => x.PurchaseOrderId != order.Id && x.PurchaseRequestLineId != null && ids.Contains(x.PurchaseRequestLineId.Value) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId && o.Status != OrderStatus.Cancelled)).ToListAsync();
                    var retained = other.Sum(x => x.EffectiveOrderedQuantity * x.UnitPriceMinor);
                    var release = commitment.AmountMinor - commitment.ReleasedMinor - retained;
                    if (release < 0 || release != decimal.Truncate(release) || release > budget.CommittedMinor) return Conflict(new { code = "COMMITMENT_RECONCILIATION_REQUIRED" });
                    commitment.ReleasedMinor += (long)release; budget.CommittedMinor -= (long)release; budget.Version++;
                }
                else if (commitment.ReleasedMinor > 0)
                {
                    var amount = replacement.Lines.Where(x => ids.Contains(x.PurchaseRequestLineId)).Sum(x => x.Quantity * x.UnitPriceMinor);
                    if (amount != decimal.Truncate(amount) || amount > long.MaxValue) return BadRequest(new { code = "ORDER_AMOUNT_INVALID" });
                    var reserve = Math.Min(commitment.ReleasedMinor, (long)amount);
                    if (budget.LimitMinor - budget.CommittedMinor < reserve) return UnprocessableEntity(new { code = "BUDGET_INSUFFICIENT" });
                    commitment.ReleasedMinor -= reserve; budget.CommittedMinor += reserve; budget.Version++;
                }
            }
            db.PurchaseOrderLines.RemoveRange(order.Lines); order.Lines.Clear();
            db.PurchaseOrderLines.AddRange(replacementLines);
            order.SupplierId = replacement.SupplierId; order.PaymentTerms = replacement.PaymentTerms.Trim(); order.AllowsAdvance = replacement.AllowsAdvance;
            order.Status = prepared is null ? OrderStatus.Draft : OrderStatus.Issued;
            order.IssuedVersion = prepared?.NewVersion;
            if (prepared is null)
            {
                var messages = await Messages(order);
                foreach (var message in messages) { message.DeliveryStatus = "Cancelled"; message.Version++; }
            }
        }
        proposal.Status = decision == "approve" ? prepared is null ? "Approved" : ConnectedPurchaseOrders.Applying : "Rejected";
        proposal.ReviewedBy = actor.UserId; proposal.Version++; order.Version++;
        Audit(order, id, "OrderAmendment" + proposal.Status, JsonSerializer.Serialize(new { command.EvidenceReference, proposal.OriginalSnapshotJson, proposal.ReplacementJson }));
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { proposal.Id, proposal.Status, proposal.Version, orderVersion = order.Version });
    }
    private async Task<IActionResult?> Validate(PurchaseOrder order, AmendmentCommand command)
    {
        if (command.Lines.Count == 0 || command.Lines.Any(x => x.Quantity <= 0 || x.UnitPriceMinor < 0)) return BadRequest(new { code = "AMENDMENT_LINES_INVALID" });
        if (!await db.Suppliers.AnyAsync(x => x.Id == command.SupplierId && x.LegalEntityId == order.LegalEntityId && x.Status == SupplierStatus.Verified)) return UnprocessableEntity(new { code = "SUPPLIER_NOT_VERIFIED" });
        foreach (var group in command.Lines.GroupBy(x => x.PurchaseRequestLineId))
        {
            var source = await db.PurchaseRequestLines.SingleOrDefaultAsync(x => x.Id == group.Key); if (source is null) return NotFound();
            var request = await db.PurchaseRequests.SingleOrDefaultAsync(x => x.Id == source.PurchaseRequestId && x.LegalEntityId == order.LegalEntityId);
            if (request is null) return NotFound();
            if (request.Status != RequestStatus.Approved || request.Currency != order.Currency || group.Any(x => x.UnitPriceMinor != source.EstimatedUnitPriceMinor)) return Conflict(new { code = "PR_REAPPROVAL_REQUIRED" });
            var other = await db.PurchaseOrderLines.Where(x => x.PurchaseOrderId != order.Id && x.PurchaseRequestLineId == source.Id && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId && o.Status != OrderStatus.Cancelled)).ToListAsync();
            if (other.Sum(x => x.EffectiveOrderedQuantity) + group.Sum(x => x.Quantity) > source.RequestedQuantity) return Conflict(new { code = "PR_QUANTITY_EXCEEDED" });
        }
        return null;
    }
    private async Task<IActionResult?> Guard(PurchaseOrder order, bool warehousePrepared = false)
    {
        if (await db.Receipts.AnyAsync(x => x.PurchaseOrderId == order.Id) || await db.SupplierInvoices.AnyAsync(x => x.PurchaseOrderId == order.Id)) return Conflict(new { code = "RECEIVED_ORDER_RECONCILIATION_REQUIRED" });
        if (await db.PurchaseAdvances.AnyAsync(x => x.PurchaseOrderId == order.Id && x.Status != "Rejected")) return Conflict(new { code = "ADVANCE_RECONCILIATION_REQUIRED" });
        var lineIds = order.Lines.Select(x => x.Id).ToArray();
        if (await db.ReplacementClaims.AnyAsync(x => lineIds.Contains(x.PurchaseOrderLineId)) || await db.VendorDefectCases.AnyAsync(x => x.PurchaseOrderLineId != null && lineIds.Contains(x.PurchaseOrderLineId.Value)) || await db.VendorDefectMappings.AnyAsync(x => lineIds.Contains(x.PurchaseOrderLineId))) return Conflict(new { code = "VENDOR_CLAIM_RECONCILIATION_REQUIRED" });
        var connected = await ConnectedPurchaseOrders.IsConnectedAsync(db, order);
        if (!warehousePrepared && await ConnectedPurchaseOrders.PendingAsync(db, order.Id))
            return Conflict(new { code = "WMS_PO_CHANGE_PENDING" });
        if (connected && (order.IssuedVersion is not null || !ConnectedPurchaseOrders.Configured(configuration, order)))
        {
            if (!warehousePrepared && (!ConnectedPurchaseOrders.Configured(configuration, order) || order.IssuedVersion is null ||
                !await ConnectedPurchaseOrders.HasHandoffAsync(db, order)))
                return Conflict(new { code = "WMS_AMENDMENT_CONTRACT_REQUIRED" });
        }
        else if (warehousePrepared || (await Messages(order)).Any(x => x.Attempts > 0 || x.LeaseUntilTicks > DateTime.UtcNow.Ticks))
            return Conflict(new { code = "WMS_AMENDMENT_CONTRACT_REQUIRED" });
        return await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId) ? null : Conflict(new { code = "SOURCE_FROZEN" });
    }
    private Task<List<OutboxMessage>> Messages(PurchaseOrder order) => db.OutboxMessages.Where(x => x.ContractId == "H01" && x.LegalEntityId == order.LegalEntityId && x.BusinessKey.StartsWith(order.Id.ToString() + ":")).ToListAsync();
    private void Audit(PurchaseOrder order, Guid id, string action, string detail) => db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, Actor = actor.UserId, AggregateId = id.ToString(), Action = action, Detail = detail });
}
public sealed record AmendmentLine(Guid PurchaseRequestLineId, decimal Quantity, long UnitPriceMinor);
public sealed record AmendmentCommand(int ExpectedVersion, Guid SupplierId, string PaymentTerms, string Reason, string EvidenceReference, IReadOnlyList<AmendmentLine> Lines, bool AllowsAdvance = false);
public sealed record AmendmentReview(int ExpectedVersion, string EvidenceReference);
