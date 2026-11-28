using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/requests")]
public sealed class RequestsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet] public async Task<IActionResult> List([FromQuery] string legalEntityId) { actor.RequireLegalEntity(legalEntityId); return Ok(await db.PurchaseRequests.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId).Include(x => x.Lines).Select(x => new RequestDto(x.Id, x.Code, x.Status, x.CostCenter, x.Currency, x.NeedByUtc, x.Version, x.Lines.Count)).ToListAsync()); }
    [HttpPost] public async Task<IActionResult> Create(CreateRequest command)
    {
        actor.RequireRole(ProcurementRoles.Requester, ProcurementRoles.Buyer); actor.RequireLegalEntity(command.LegalEntityId);
        if (string.IsNullOrWhiteSpace(command.Code) || string.IsNullOrWhiteSpace(command.CostCenter) || command.NeedByUtc <= DateTimeOffset.UtcNow || command.Lines.Count == 0) return Problem(statusCode: 400, title: "VALIDATION_ERROR", detail: "PR cần mã, cost center, need-by tương lai và ít nhất một dòng.");
        if (command.Lines.Any(x => x.Quantity <= 0 || x.UnitPriceMinor < 0 || string.IsNullOrWhiteSpace(x.SkuId) || string.IsNullOrWhiteSpace(x.Uom))) return Problem(statusCode: 400, title: "VALIDATION_ERROR", detail: "SKU, UOM, quantity hoặc giá dự kiến không hợp lệ.");
        if (!await ValidCatalog(command.LegalEntityId, command.Lines.Select(x => (x.SkuId.Trim(), x.Uom.Trim(), x.Quantity)))) return BadRequest(new { code = "SKU_UOM_OR_QUANTITY_STEP_INVALID" });
        var request = new PurchaseRequest { LegalEntityId = command.LegalEntityId, Code = command.Code.Trim().ToUpperInvariant(), CostCenter = command.CostCenter.Trim(), Currency = command.Currency.Trim().ToUpperInvariant(), CreatedBy = actor.UserId, NeedByUtc = command.NeedByUtc, DemandReference = command.DemandReference?.Trim(), SplitReason = command.SplitReason?.Trim(), UnknownPriceReason = command.UnknownPriceReason?.Trim() };
        request.Lines.AddRange(command.Lines.Select(x => new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = x.SkuId.Trim(), Uom = x.Uom.Trim(), RequestedQuantity = x.Quantity, EstimatedUnitPriceMinor = x.UnitPriceMinor })); db.PurchaseRequests.Add(request); db.AuditEvents.Add(new AuditEvent { LegalEntityId = request.LegalEntityId, Actor = actor.UserId, Action = "RequestCreated", AggregateId = request.Id.ToString(), Detail = request.Code }); await db.SaveChangesAsync(); return CreatedAtAction(nameof(Get), new { id = request.Id }, new RequestDto(request.Id, request.Code, request.Status, request.CostCenter, request.Currency, request.NeedByUtc, request.Version, request.Lines.Count));
    }
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var item = await db.PurchaseRequests.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        var revisionRows = await db.RequestRevisions.AsNoTracking().Where(x => x.PurchaseRequestId == id).OrderBy(x => x.RequestVersion).ToListAsync();
        var priceExceptionRows = await db.PriceExceptionAcceptances.AsNoTracking().Where(x => x.PurchaseRequestId == id).Select(x => new { x.Id, x.RequestRevisionId, x.AcceptedBy, x.Reason, x.EvidenceReference, x.RecordedAtUtc }).ToListAsync();
        var priceExceptions = priceExceptionRows.OrderBy(x => x.RecordedAtUtc);
        var revisions = revisionRows.Select(x => new { x.Id, x.RequestVersion, x.SubmittedBy, x.RecordedAtUtc, x.ApprovalPolicyId, x.ApprovalPolicyVersion, x.RequiredApprovalRole, demandAmountMinor = x.DemandAmountMinor.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        return Ok(new { item.Id, item.Code, item.LegalEntityId, item.Status, item.CostCenter, item.Currency, item.NeedByUtc, item.CreatedBy, item.Version, item.DemandReference, item.SplitReason, item.UnknownPriceReason, priceExceptions, lineCount = item.Lines.Count, revisions,
            lines = item.Lines.Select(x => new { x.Id, x.SkuId, x.Uom, quantity = x.RequestedQuantity.ToString("G29", System.Globalization.CultureInfo.InvariantCulture), unitPriceMinor = x.EstimatedUnitPriceMinor.ToString(System.Globalization.CultureInfo.InvariantCulture) }) });
    }
    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateRequest command)
    {
        actor.RequireRole(ProcurementRoles.Requester, ProcurementRoles.Buyer);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var item = await db.PurchaseRequests.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        if (item.CreatedBy != actor.UserId) return Forbid();
        if (item.Version != command.ExpectedVersion || item.Status is not (RequestStatus.Draft or RequestStatus.Rejected or RequestStatus.PriceClarification)) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Reason) || string.IsNullOrWhiteSpace(command.CostCenter) || string.IsNullOrWhiteSpace(command.Currency) || command.Currency.Length != 3 || command.NeedByUtc <= DateTimeOffset.UtcNow || command.Lines.Count == 0 || command.Lines.Any(x => string.IsNullOrWhiteSpace(x.SkuId) || string.IsNullOrWhiteSpace(x.Uom) || x.Quantity <= 0 || x.UnitPriceMinor < 0)) return BadRequest(new { code = "PR_EDIT_INVALID" });
        if (!await ValidCatalog(item.LegalEntityId, command.Lines.Select(x => (x.SkuId.Trim(), x.Uom.Trim(), x.Quantity)))) return BadRequest(new { code = "SKU_UOM_OR_QUANTITY_STEP_INVALID" });
        var oldIds = item.Lines.Select(x => x.Id).ToArray();
        if (await db.PurchaseOrderLines.AnyAsync(x => x.PurchaseRequestLineId != null && oldIds.Contains(x.PurchaseRequestLineId.Value))) return Conflict(new { code = "PR_ALREADY_ALLOCATED" });
        db.PurchaseRequestLines.RemoveRange(item.Lines); item.Lines.Clear();
        var newLines = command.Lines.Select(x => new PurchaseRequestLine { PurchaseRequestId = id, SkuId = x.SkuId.Trim(), Uom = x.Uom.Trim(), RequestedQuantity = x.Quantity, EstimatedUnitPriceMinor = x.UnitPriceMinor }).ToArray();
        db.PurchaseRequestLines.AddRange(newLines);
        item.CostCenter = command.CostCenter.Trim(); item.Currency = command.Currency.Trim().ToUpperInvariant(); item.NeedByUtc = command.NeedByUtc.ToUniversalTime(); item.Version++;
        item.DemandReference = command.DemandReference?.Trim(); item.SplitReason = command.SplitReason?.Trim(); item.UnknownPriceReason = command.UnknownPriceReason?.Trim();
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "RequestRevised", AggregateId = id.ToString(), Detail = command.Reason });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { item.Id, item.Status, item.Version });
    }

    [HttpPost("{id:guid}/submit")]
    public async Task<IActionResult> Submit(Guid id, VersionCommand command)
    {
        actor.RequireRole(ProcurementRoles.Requester, ProcurementRoles.Buyer);
        await using var tx = await CommandTransaction.BeginAsync(db);
        var scopes = actor.LegalEntities.ToArray();
        var item = await db.PurchaseRequests.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        if (item.CreatedBy != actor.UserId) return Forbid();
        if (item.Version != command.ExpectedVersion) return Conflict(new { code = "VERSION_CONFLICT" });
        if (item.Status is not (RequestStatus.Draft or RequestStatus.Rejected or RequestStatus.PriceClarification)) return Conflict(new { code = "STATE_CONFLICT" });
        if (item.Lines.Count == 0 || item.Lines.Any(x => x.RequestedQuantity <= 0 || x.EstimatedUnitPriceMinor < 0)) return BadRequest(new { code = "INVALID_LINES" });
        if (!await ValidCatalog(item.LegalEntityId, item.Lines.Select(x => (x.SkuId, x.Uom, x.RequestedQuantity)))) return BadRequest(new { code = "SKU_UOM_OR_QUANTITY_STEP_INVALID" });
        if (string.IsNullOrWhiteSpace(item.Currency) || item.Currency.Length != 3) return BadRequest(new { code = "CURRENCY_REQUIRED" });
        if (item.Lines.Any(x => x.EstimatedUnitPriceMinor == 0) && string.IsNullOrWhiteSpace(item.UnknownPriceReason)) return UnprocessableEntity(new { code = "UNKNOWN_PRICE_REASON_REQUIRED" });
        var policy = await db.ApprovalPolicies.AsNoTracking().Where(x => x.LegalEntityId == item.LegalEntityId && x.CostCenter == item.CostCenter && x.Currency == item.Currency).OrderByDescending(x => x.PolicyVersion).FirstOrDefaultAsync();
        if (policy?.RequireDemandReference == true && string.IsNullOrWhiteSpace(item.DemandReference)) return UnprocessableEntity(new { code = "DEMAND_REFERENCE_REQUIRED" });
        var demand = await DemandAmount(item);
        if (demand.Error is not null) return UnprocessableEntity(new { code = demand.Error });
        var requiredRole = ProcurementRoles.Approver;
        if (policy is not null)
        {
            var band = System.Text.Json.JsonSerializer.Deserialize<ApprovalBand[]>(policy.BandsJson)!.FirstOrDefault(x => x.CeilingMinor >= demand.Amount);
            if (band is null) return UnprocessableEntity(new { code = "DOA_LIMIT_EXCEEDED" });
            requiredRole = band.RequiredRole;
        }
        item.Status = RequestStatus.Submitted; item.Version++;
        db.RequestRevisions.Add(new RequestRevision { PurchaseRequestId = item.Id, RequestVersion = item.Version, SubmittedBy = actor.UserId,
            ApprovalPolicyId = policy?.Id, ApprovalPolicyVersion = policy?.PolicyVersion ?? 0, RequiredApprovalRole = requiredRole, DemandAmountMinor = demand.Amount,
            SnapshotJson = System.Text.Json.JsonSerializer.Serialize(new { item.Code, item.CostCenter, item.Currency, item.NeedByUtc, item.DemandReference, item.SplitReason, item.UnknownPriceReason, lines = item.Lines.Select(x => new { x.Id, x.SkuId, x.Uom, x.RequestedQuantity, x.EstimatedUnitPriceMinor }) }) });
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "RequestSubmitted", AggregateId = item.Id.ToString(), Detail = $"Revision {item.Version}" });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { item.Id, item.Status, item.Version });
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, DecisionCommand command)
    {
        actor.RequireRole(ProcurementRoles.Requester, ProcurementRoles.Buyer);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var item = await db.PurchaseRequests.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        if (item.CreatedBy != actor.UserId && !actor.Roles.Contains(ProcurementRoles.Buyer)) return Forbid();
        if (item.Version != command.ExpectedVersion || item.Status == RequestStatus.Cancelled) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Reason)) return BadRequest(new { code = "REASON_REQUIRED" });
        var commitment = await db.BudgetCommitments.SingleOrDefaultAsync(x => x.PurchaseRequestId == id);
        long release = 0;
        if (commitment is not null && !commitment.Released)
        {
            var lineIds = item.Lines.Select(x => x.Id).ToArray();
            var used = await db.PurchaseOrderLines.Where(x => x.PurchaseRequestLineId != null && lineIds.Contains(x.PurchaseRequestLineId.Value) && db.PurchaseOrders.Any(o => o.Id == x.PurchaseOrderId && o.Status != OrderStatus.Cancelled)).ToListAsync();
            var retained = used.Sum(x => x.EffectiveOrderedQuantity * x.UnitPriceMinor);
            if (retained != decimal.Truncate(retained) || retained > commitment.AmountMinor) return Conflict(new { code = "COMMITMENT_RECONCILIATION_REQUIRED" });
            release = commitment.AmountMinor - commitment.ReleasedMinor - (long)retained;
            if (release < 0) return Conflict(new { code = "COMMITMENT_RECONCILIATION_REQUIRED" });
            var policy = await db.BudgetPolicies.SingleAsync(x => x.Id == commitment.BudgetPolicyId);
            if (policy.CommittedMinor < release) return Conflict(new { code = "COMMITMENT_RECONCILIATION_REQUIRED" });
            policy.CommittedMinor -= release; policy.Version++;
            commitment.Released = true;
            commitment.ReleasedMinor += release;
        }
        item.Status = RequestStatus.Cancelled; item.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "RequestCancelled", AggregateId = item.Id.ToString(), Detail = System.Text.Json.JsonSerializer.Serialize(new { command.Reason, releasedMinor = release }) });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { item.Id, item.Status, item.Version, releasedMinor = release });
    }
    [HttpPost("{id:guid}/accept-price-exception")]
    public async Task<IActionResult> AcceptPriceException(Guid id, PriceExceptionDecision command)
    {
        actor.RequireRole(ProcurementRoles.Approver);
        await using var tx = await CommandTransaction.BeginAsync(db);
        var scopes = actor.LegalEntities.ToArray();
        var item = await db.PurchaseRequests.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        if (item.CreatedBy == actor.UserId) return Forbid();
        if (item.Status != RequestStatus.Submitted || item.Version != command.ExpectedVersion) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(item.UnknownPriceReason) || !item.Lines.Any(x => x.EstimatedUnitPriceMinor == 0) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "PRICE_EXCEPTION_EVIDENCE_REQUIRED" });
        var revision = await db.RequestRevisions.SingleAsync(x => x.PurchaseRequestId == id && x.RequestVersion == item.Version);
        var acceptance = new PriceExceptionAcceptance { PurchaseRequestId = id, RequestRevisionId = revision.Id, AcceptedBy = actor.UserId, Reason = item.UnknownPriceReason, EvidenceReference = command.EvidenceReference };
        db.PriceExceptionAcceptances.Add(acceptance); item.Status = RequestStatus.PriceClarification; item.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "UnknownPriceReasonAccepted", AggregateId = id.ToString(), Detail = System.Text.Json.JsonSerializer.Serialize(new { acceptance.Id, acceptance.RequestRevisionId, acceptance.Reason, acceptance.EvidenceReference, budgetEffect = "NONE" }) });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { item.Id, item.Status, item.Version, budgetEffect = "NONE", priceConfirmationRequired = true });
    }
    [HttpPost("{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, DecisionCommand command)
    {
        await using var tx = await CommandTransaction.BeginAsync(db);
        var scopes = actor.LegalEntities.ToArray();
        var item = await db.PurchaseRequests.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        actor.RequireRole(ProcurementRoles.Approver);
        if (item.CreatedBy == actor.UserId) return Problem(statusCode: 403, title: "SOD_DENIED", detail: "Người lập không được duyệt cuối PR của chính mình.");
        if (item.Version != command.ExpectedVersion || item.Status != RequestStatus.Submitted) return Problem(statusCode: 409, title: "VERSION_OR_STATE_CONFLICT");
        var revision = await db.RequestRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.PurchaseRequestId == id && x.RequestVersion == item.Version);
        if (revision is not null && !string.IsNullOrWhiteSpace(revision.RequiredApprovalRole))
        {
            actor.RequireRole(revision.RequiredApprovalRole);
            var demand = await DemandAmount(item);
            if (demand.Error is not null) return UnprocessableEntity(new { code = demand.Error });
            if (demand.Amount > revision.DemandAmountMinor) return Conflict(new { code = "DEMAND_CHANGED_RESUBMIT_REQUIRED" });
        }
        if (item.Lines.Any(x => x.EstimatedUnitPriceMinor == 0)) return UnprocessableEntity(new { code = "PRICE_CONFIRMATION_REQUIRED", detail = "Chấp nhận ngoại lệ giá để làm rõ; chỉ duyệt ngân sách sau khi xác nhận giá." });
        var period = item.NeedByUtc.ToString("yyyy-MM");
        var policy = await db.BudgetPolicies.SingleOrDefaultAsync(x => x.LegalEntityId == item.LegalEntityId && x.CostCenter == item.CostCenter && x.Currency == item.Currency && x.Period == period);
        if (policy is null) return UnprocessableEntity(new { code = "BUDGET_POLICY_MISSING" });
        var amount = item.Lines.Sum(x => checked(x.RequestedQuantity * x.EstimatedUnitPriceMinor));
        if (amount != decimal.Truncate(amount) || amount > long.MaxValue || policy.LimitMinor - policy.CommittedMinor < (long)amount) return UnprocessableEntity(new { code = "BUDGET_INSUFFICIENT" });
        policy.CommittedMinor += (long)amount; policy.Version++;
        db.BudgetCommitments.Add(new BudgetCommitment { PurchaseRequestId = item.Id, BudgetPolicyId = policy.Id, AmountMinor = (long)amount });
        item.Status = RequestStatus.Approved; item.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "RequestApproved", AggregateId = item.Id.ToString(), Detail = System.Text.Json.JsonSerializer.Serialize(new { command.Reason, revision?.ApprovalPolicyId, revision?.ApprovalPolicyVersion, revision?.RequiredApprovalRole, revision?.DemandAmountMinor }) });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { item.Id, item.Status, item.Version });
    }
    [HttpPost("{id:guid}/reject")] public async Task<IActionResult> Reject(Guid id, DecisionCommand command) { var item = await db.PurchaseRequests.FindAsync(id); if (item is null) return NotFound(); actor.RequireLegalEntity(item.LegalEntityId); actor.RequireRole(ProcurementRoles.Approver); if (string.IsNullOrWhiteSpace(command.Reason)) return Problem(statusCode: 400, title: "VALIDATION_ERROR", detail: "Từ chối cần lý do."); if (item.Version != command.ExpectedVersion || item.Status != RequestStatus.Submitted) return Problem(statusCode: 409, title: "VERSION_OR_STATE_CONFLICT"); item.Status = RequestStatus.Rejected; item.Version++; db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "RequestRejected", AggregateId = item.Id.ToString(), Detail = command.Reason }); await db.SaveChangesAsync(); return Ok(new { item.Id, item.Status, item.Version }); }
    private async Task<(long Amount, string? Error)> DemandAmount(PurchaseRequest request)
    {
        var group = string.IsNullOrWhiteSpace(request.DemandReference) ? new List<PurchaseRequest> { request } : await db.PurchaseRequests.AsNoTracking().Include(x => x.Lines).Where(x => x.LegalEntityId == request.LegalEntityId && x.DemandReference == request.DemandReference && x.Status != RequestStatus.Cancelled).ToListAsync();
        if (group.Any(x => x.Currency != request.Currency)) return (0, "DEMAND_FX_POLICY_REQUIRED");
        if (group.Any(x => x.CostCenter != request.CostCenter)) return (0, "DEMAND_COST_CENTER_MISMATCH");
        if (group.Count > 1 && string.IsNullOrWhiteSpace(request.SplitReason)) return (0, "DEMAND_SPLIT_REASON_REQUIRED");
        var total = group.SelectMany(x => x.Lines).Sum(x => checked(x.RequestedQuantity * x.EstimatedUnitPriceMinor));
        return total != decimal.Truncate(total) || total > long.MaxValue ? (0, "DEMAND_AMOUNT_INVALID") : ((long)total, null);
    }
    private async Task<bool> ValidCatalog(string entity, IEnumerable<(string Sku, string Uom, decimal Quantity)> lines)
    {
        var inputs = lines.ToArray(); var ids = inputs.Select(x => x.Sku).Distinct().ToArray();
        var catalog = await db.CatalogItems.AsNoTracking().Where(x => x.LegalEntityId == entity && ids.Contains(x.SkuId)).ToDictionaryAsync(x => x.SkuId);
        return inputs.All(x => catalog.TryGetValue(x.Sku, out var item) && item.Accepts(x.Uom, x.Quantity));
    }
}
public sealed record CreateRequest(string LegalEntityId, string Code, string CostCenter, string Currency, DateTimeOffset NeedByUtc, IReadOnlyList<CreateRequestLine> Lines, string? DemandReference = null, string? SplitReason = null, string? UnknownPriceReason = null);
public sealed record CreateRequestLine(string SkuId, string Uom, decimal Quantity, long UnitPriceMinor);
public sealed record PriceExceptionDecision(int ExpectedVersion, string EvidenceReference);
public sealed record RequestDto(Guid Id, string Code, RequestStatus Status, string CostCenter, string Currency, DateTimeOffset NeedByUtc, int Version, int LineCount);
public sealed record DecisionCommand(int ExpectedVersion, string Reason);
public sealed record UpdateRequest(int ExpectedVersion, string CostCenter, string Currency, DateTimeOffset NeedByUtc, IReadOnlyList<CreateRequestLine> Lines, string Reason, string? DemandReference = null, string? SplitReason = null, string? UnknownPriceReason = null);
