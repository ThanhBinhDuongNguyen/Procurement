using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/invoices")]
public sealed class InvoicesController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        return Ok(await db.SupplierInvoices.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId)).OrderBy(x => x.InvoiceNumber)
            .Select(x => new { x.Id, x.InvoiceNumber, x.PurchaseOrderId, x.Currency, x.Version }).ToListAsync());
    }
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var invoice = await db.SupplierInvoices.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (invoice is null) return NotFound();
        var ids = invoice.Lines.Select(x => x.Id).ToArray();
        var allocations = await db.ReceiptInvoiceAllocations.AsNoTracking().Where(x => ids.Contains(x.SupplierInvoiceLineId)).ToListAsync();
        var finance = await db.FinanceMatchProjections.AsNoTracking().Where(x => x.SupplierInvoiceId == id).OrderByDescending(x => x.MatchVersion).FirstOrDefaultAsync();
        return Ok(new { invoice.Id, invoice.InvoiceNumber, invoice.PurchaseOrderId, invoice.Currency, invoice.Version, invoice.EvidenceReference,
            financeStatus = finance?.Status, financeVersion = finance?.MatchVersion,
            lines = invoice.Lines.Select(x => new { x.Id, x.PurchaseOrderLineId, quantity = x.Quantity.ToString("G29", CultureInfo.InvariantCulture), unitPriceMinor = x.UnitPriceMinor.ToString(CultureInfo.InvariantCulture),
                allocatedQty = allocations.Where(a => a.SupplierInvoiceLineId == x.Id).Sum(a => a.Quantity).ToString("G29", CultureInfo.InvariantCulture) }),
            allocations = allocations.Select(x => new { x.Id, x.ReceiptLineId, invoiceLineId = x.SupplierInvoiceLineId, quantity = x.Quantity.ToString("G29", CultureInfo.InvariantCulture) }) });
    }
    [HttpPost]
    public async Task<IActionResult> Create(InvoiceCommand command)
    {
        actor.RequireRole(ProcurementRoles.Ap);
        actor.RequireLegalEntity(command.LegalEntityId);
        if (string.IsNullOrWhiteSpace(command.InvoiceNumber) || string.IsNullOrWhiteSpace(command.EvidenceReference) || command.Lines.Count == 0 || command.Lines.Any(x => x.Quantity <= 0 || x.UnitPriceMinor < 0)) return BadRequest(new { code = "INVOICE_INVALID" });
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == command.PurchaseOrderId && x.LegalEntityId == command.LegalEntityId);
        if (order is null) return NotFound();
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        if (order.Status is OrderStatus.Draft or OrderStatus.Cancelled) return Conflict(new { code = "PO_NOT_ISSUED" });
        if (command.Lines.Any(x => order.Lines.All(l => l.Id != x.PurchaseOrderLineId))) return BadRequest(new { code = "PO_LINE_MISMATCH" });
        var invoice = new SupplierInvoice { LegalEntityId = order.LegalEntityId, SupplierId = order.SupplierId, PurchaseOrderId = order.Id, Currency = order.Currency, InvoiceNumber = command.InvoiceNumber.Trim().ToUpperInvariant(), EvidenceReference = command.EvidenceReference };
        invoice.Lines.AddRange(command.Lines.Select(x => new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = x.PurchaseOrderLineId, Quantity = x.Quantity, UnitPriceMinor = x.UnitPriceMinor }));
        db.SupplierInvoices.Add(invoice);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, Actor = actor.UserId, Action = "InvoiceRecorded", AggregateId = invoice.Id.ToString(), Detail = invoice.EvidenceReference });
        await db.SaveChangesAsync();
        return Ok(new { invoice.Id, invoice.InvoiceNumber, invoice.Version, invoice.Currency });
    }

    [HttpPost("{id:guid}/allocate")]
    public async Task<IActionResult> Allocate(Guid id, AllocationCommand command)
    {
        actor.RequireRole(ProcurementRoles.Ap);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var invoice = await db.SupplierInvoices.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (invoice is null) return NotFound();
        if (invoice.Version != command.ExpectedVersion) return Conflict(new { code = "VERSION_CONFLICT" });
        if (command.Lines.Count == 0 || command.Lines.Any(x => x.Quantity <= 0) || command.Lines.Select(x => (x.ReceiptLineId, x.InvoiceLineId)).Distinct().Count() != command.Lines.Count) return BadRequest(new { code = "ALLOCATION_INVALID" });
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleAsync(x => x.Id == invoice.PurchaseOrderId);
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        foreach (var group in command.Lines.GroupBy(x => x.ReceiptLineId))
        {
            var receipt = await db.ReceiptLines.SingleOrDefaultAsync(x => x.Id == group.Key && db.Receipts.Any(r => r.Id == x.ReceiptId && r.PurchaseOrderId == order.Id && r.LegalEntityId == invoice.LegalEntityId && r.Status == ReceiptStatus.QcConfirmed));
            if (receipt is null) return NotFound();
            var used = (await db.ReceiptInvoiceAllocations.Where(x => x.ReceiptLineId == receipt.Id).Select(x => x.Quantity).ToListAsync()).Sum();
            if (used + group.Sum(x => x.Quantity) > receipt.EligibleAcceptedQuantity) return Conflict(new { code = "GRN_ALLOCATION_EXCEEDED" });
            if (group.Any(x => invoice.Lines.All(l => l.Id != x.InvoiceLineId || l.PurchaseOrderLineId != receipt.PurchaseOrderLineId))) return BadRequest(new { code = "LINE_MISMATCH" });
        }
        foreach (var group in command.Lines.GroupBy(x => x.InvoiceLineId))
        {
            var line = invoice.Lines.SingleOrDefault(x => x.Id == group.Key);
            if (line is null) return NotFound();
            var used = (await db.ReceiptInvoiceAllocations.Where(x => x.SupplierInvoiceLineId == line.Id).Select(x => x.Quantity).ToListAsync()).Sum();
            if (used + group.Sum(x => x.Quantity) > line.Quantity) return Conflict(new { code = "INVOICE_ALLOCATION_EXCEEDED" });
        }
        foreach (var input in command.Lines) db.ReceiptInvoiceAllocations.Add(new ReceiptInvoiceAllocation { ReceiptLineId = input.ReceiptLineId, SupplierInvoiceLineId = input.InvoiceLineId, Quantity = input.Quantity });
        // Updating the common PO version serializes competing allocations across invoices.
        order.Version++; invoice.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = invoice.LegalEntityId, Actor = actor.UserId, Action = "ReceiptAllocated", AggregateId = invoice.Id.ToString(), Detail = invoice.EvidenceReference });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { invoice.Id, invoice.Version });
    }

    [HttpGet("{id:guid}/matching-preview")]
    public async Task<IActionResult> Preview(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var invoice = await db.SupplierInvoices.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (invoice is null) return NotFound();
        var poLines = await db.PurchaseOrderLines.Where(x => x.PurchaseOrderId == invoice.PurchaseOrderId).ToDictionaryAsync(x => x.Id);
        var ids = invoice.Lines.Select(x => x.Id).ToArray();
        var allocations = await db.ReceiptInvoiceAllocations.Where(x => ids.Contains(x.SupplierInvoiceLineId)).ToListAsync();
        var receiptIds = allocations.Select(x => x.ReceiptLineId).Distinct().ToArray();
        var receipts = await db.ReceiptLines.Where(x => receiptIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        var allAllocations = await db.ReceiptInvoiceAllocations.Where(x => receiptIds.Contains(x.ReceiptLineId)).ToListAsync();
        var policy = await db.MatchingTolerancePolicies.AsNoTracking().Where(x => x.LegalEntityId == invoice.LegalEntityId && x.Currency == invoice.Currency).OrderByDescending(x => x.PolicyVersion).FirstOrDefaultAsync();
        var variance = invoice.Lines.Sum(x => Math.Abs((decimal)x.UnitPriceMinor - poLines[x.PurchaseOrderLineId].UnitPriceMinor) * x.Quantity);
        var totalWithinPolicy = variance <= (policy?.InvoiceVarianceMinor ?? 0);
        var lines = invoice.Lines.Select(x =>
        {
            var own = allocations.Where(a => a.SupplierInvoiceLineId == x.Id).ToArray(); var eligible = own.Sum(a => a.Quantity);
            var returned = own.Any(a => allAllocations.Where(v => v.ReceiptLineId == a.ReceiptLineId).Sum(v => v.Quantity) > receipts[a.ReceiptLineId].EligibleAcceptedQuantity);
            var expectedPrice = poLines[x.PurchaseOrderLineId].UnitPriceMinor;
            var unitWithinPolicy = Math.Abs((decimal)x.UnitPriceMinor - expectedPrice) * 10000 <= (decimal)expectedPrice * (policy?.UnitPriceBasisPoints ?? 0);
            return new { invoiceLineId = x.Id, eligibleQty = eligible.ToString("G29", CultureInfo.InvariantCulture), invoicedQty = x.Quantity.ToString("G29", CultureInfo.InvariantCulture), status = !returned && eligible == x.Quantity && unitWithinPolicy && totalWithinPolicy ? "MATCHED" : "HOLD", reasonCode = returned ? "RETURNED_QC_ALLOCATION_REVIEW" : eligible != x.Quantity ? "QUANTITY_ALLOCATION_MISMATCH" : !unitWithinPolicy || !totalWithinPolicy ? "PRICE_OUTSIDE_APPROVED_TOLERANCE" : policy is null ? "ZERO_TOLERANCE" : "WITHIN_APPROVED_TOLERANCE" };
        }).ToArray();
        return Ok(new { invoice.Id, invoice.Version, invoice.Currency, status = lines.All(x => x.status == "MATCHED") ? "MATCHED" : "HOLD", authority = "LOCAL_EVIDENCE", policyId = policy?.Id, policyVersion = policy?.PolicyVersion ?? 0, unitPriceBasisPoints = policy?.UnitPriceBasisPoints ?? 0, invoiceVarianceLimitMinor = (policy?.InvoiceVarianceMinor ?? 0).ToString(CultureInfo.InvariantCulture), varianceMinor = variance.ToString("G29", CultureInfo.InvariantCulture), lines });
    }
    [HttpPost("{id:guid}/reallocate")]
    public async Task<IActionResult> Reallocate(Guid id, ReallocationCommand command)
    {
        actor.RequireRole(ProcurementRoles.Ap);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var invoice = await db.SupplierInvoices.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (invoice is null) return NotFound();
        if (invoice.Version != command.ExpectedVersion) return Conflict(new { code = "VERSION_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Reason) || string.IsNullOrWhiteSpace(command.EvidenceReference) || command.Lines.Any(x => x.Quantity <= 0) || command.Lines.Select(x => (x.ReceiptLineId, x.InvoiceLineId)).Distinct().Count() != command.Lines.Count) return BadRequest(new { code = "REALLOCATION_INVALID" });
        var order = await db.VisibleOrders(actor).SingleAsync(x => x.Id == invoice.PurchaseOrderId);
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        var invoiceIds = invoice.Lines.Select(x => x.Id).ToArray();
        foreach (var group in command.Lines.GroupBy(x => x.ReceiptLineId))
        {
            var receipt = await db.ReceiptLines.SingleOrDefaultAsync(x => x.Id == group.Key && db.Receipts.Any(r => r.Id == x.ReceiptId && r.PurchaseOrderId == order.Id && r.Status == ReceiptStatus.QcConfirmed));
            if (receipt is null) return NotFound();
            if (group.Any(x => invoice.Lines.All(l => l.Id != x.InvoiceLineId || l.PurchaseOrderLineId != receipt.PurchaseOrderLineId))) return BadRequest(new { code = "LINE_MISMATCH" });
            var other = (await db.ReceiptInvoiceAllocations.Where(x => x.ReceiptLineId == receipt.Id && !invoiceIds.Contains(x.SupplierInvoiceLineId)).Select(x => x.Quantity).ToListAsync()).Sum();
            if (other + group.Sum(x => x.Quantity) > receipt.EligibleAcceptedQuantity) return Conflict(new { code = "GRN_ALLOCATION_EXCEEDED" });
        }
        foreach (var group in command.Lines.GroupBy(x => x.InvoiceLineId))
            if (invoice.Lines.All(x => x.Id != group.Key) || group.Sum(x => x.Quantity) > invoice.Lines.Single(x => x.Id == group.Key).Quantity) return BadRequest(new { code = "INVOICE_ALLOCATION_EXCEEDED" });
        var previous = await db.ReceiptInvoiceAllocations.Where(x => invoiceIds.Contains(x.SupplierInvoiceLineId)).ToListAsync();
        var evidence = System.Text.Json.JsonSerializer.Serialize(new { command.Reason, command.EvidenceReference, previous = previous.Select(x => new { x.ReceiptLineId, invoiceLineId = x.SupplierInvoiceLineId, x.Quantity }), replacement = command.Lines });
        db.ReceiptInvoiceAllocations.RemoveRange(previous);
        db.ReceiptInvoiceAllocations.AddRange(command.Lines.Select(x => new ReceiptInvoiceAllocation { ReceiptLineId = x.ReceiptLineId, SupplierInvoiceLineId = x.InvoiceLineId, Quantity = x.Quantity }));
        invoice.Version++; order.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = invoice.LegalEntityId, Actor = actor.UserId, Action = "InvoiceReallocated", AggregateId = id.ToString(), Detail = evidence });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { invoice.Id, invoice.Version });
    }
    [HttpPost("{id:guid}/assess")]
    public async Task<IActionResult> Assess(Guid id, MatchingAssessment command)
    {
        actor.RequireRole(ProcurementRoles.Ap);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var invoice = await db.SupplierInvoices.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (invoice is null) return NotFound();
        if (invoice.Version != command.ExpectedVersion) return Conflict(new { code = "VERSION_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "MATCHING_EVIDENCE_REQUIRED" });
        var order = await db.VisibleOrders(actor).SingleAsync(x => x.Id == invoice.PurchaseOrderId);
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        var preview = await Preview(id) as OkObjectResult;
        if (preview is null) return NotFound();
        var snapshot = System.Text.Json.JsonSerializer.SerializeToElement(preview.Value);
        var status = snapshot.GetProperty("status").GetString()!;
        var assessment = new MatchCase { SupplierInvoiceId = id, InvoiceVersion = invoice.Version, Status = status, ReasonCode = status == "HOLD" ? "QUANTITY_PRICE_OR_RETURN_VARIANCE" : snapshot.GetProperty("policyVersion").GetInt32() > 0 ? "WITHIN_APPROVED_TOLERANCE" : "WITHIN_ZERO_TOLERANCE", CreatedBy = actor.UserId, EvidenceReference = command.EvidenceReference, SnapshotJson = snapshot.GetRawText() };
        db.MatchCases.Add(assessment); invoice.Version++; order.Version++;
        if (status == "HOLD")
        {
            var reason = "MATCHING_" + id.ToString("N"); var reference = order.Id.ToString();
            var exception = await db.ExceptionCases.SingleOrDefaultAsync(x => x.LegalEntityId == invoice.LegalEntityId && x.ReferenceId == reference && x.ReasonCode == reason);
            if (exception is null) db.ExceptionCases.Add(new ExceptionCase { LegalEntityId = invoice.LegalEntityId, ReferenceId = reference, ReasonCode = reason, Owner = actor.UserId, Evidence = command.EvidenceReference, Status = ExceptionStatus.WaitingExternal });
            else { exception.Status = ExceptionStatus.WaitingExternal; exception.Evidence = command.EvidenceReference; exception.ClosureRequestedBy = null; exception.VerifiedOutcomeReference = null; exception.Version++; }
        }
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = invoice.LegalEntityId, Actor = actor.UserId, AggregateId = assessment.Id.ToString(), Action = "LocalMatchAssessed", Detail = assessment.SnapshotJson });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { assessment.Id, assessment.Status, assessment.ReasonCode, invoiceVersion = invoice.Version, authority = "LOCAL_EVIDENCE" });
    }
    [HttpGet("{id:guid}/assessments")]
    public async Task<IActionResult> Assessments(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        if (!await db.SupplierInvoices.AnyAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId))) return NotFound();
        return Ok(await db.MatchCases.AsNoTracking().Where(x => x.SupplierInvoiceId == id).OrderByDescending(x => x.InvoiceVersion).Select(x => new { x.Id, x.InvoiceVersion, x.Status, x.ReasonCode, x.EvidenceReference, x.CreatedBy, x.RecordedAtUtc, approval = db.LocalMatchApprovals.Where(a => a.MatchCaseId == x.Id).Select(a => new { a.ApprovedBy, a.EvidenceReference, a.InvoiceVersion, a.RecordedAtUtc }).SingleOrDefault() }).ToListAsync());
    }
    [HttpPost("{id:guid}/assessments/{assessmentId:guid}/approve-local")]
    public async Task<IActionResult> ApproveLocal(Guid id, Guid assessmentId, LocalMatchDecision command)
    {
        actor.RequireRole(ProcurementRoles.Approver);
        await using var tx = await CommandTransaction.BeginAsync(db);
        var invoice = await db.SupplierInvoices.SingleOrDefaultAsync(x => x.Id == id && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (invoice is null) return NotFound();
        var assessment = await db.MatchCases.SingleOrDefaultAsync(x => x.Id == assessmentId && x.SupplierInvoiceId == id);
        if (assessment is null) return NotFound();
        var maker = await db.AuditEvents.Where(x => x.LegalEntityId == invoice.LegalEntityId && x.AggregateId == id.ToString() && x.Action == "InvoiceRecorded").Select(x => x.Actor).FirstOrDefaultAsync();
        if (maker is null) return UnprocessableEntity(new { code = "INVOICE_MAKER_EVIDENCE_REQUIRED" });
        if (assessment.CreatedBy == actor.UserId || maker == actor.UserId) return Forbid();
        if (invoice.Version != command.ExpectedVersion || invoice.Version != assessment.InvoiceVersion + 1 || assessment.Status != "MATCHED") return Conflict(new { code = "ASSESSMENT_VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "REVIEW_EVIDENCE_REQUIRED" });
        var order = await db.VisibleOrders(actor).SingleAsync(x => x.Id == invoice.PurchaseOrderId);
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == order.LegalEntityId && x.WarehouseId == order.WarehouseId);
        if (authority?.Mode == "Connected" || await db.FinanceMatchProjections.AnyAsync(x => x.SupplierInvoiceId == id)) return Conflict(new { code = "FINANCE_AUTHORITY_ALREADY_OBSERVED" });
        var corrections = await db.ReceiptCorrections.Where(x => x.Status == "Applied" && db.Receipts.Any(r => r.Id == x.OriginalReceiptId && r.PurchaseOrderId == order.Id)).Select(x => x.AppliedAtUtc).ToListAsync();
        var returns = await db.SupplierReturns.Where(x => x.Status == "Completed" && x.ReturnedAcceptedQuantity > 0 && db.ReceiptLines.Any(l => l.Id == x.ReceiptLineId && db.Receipts.Any(r => r.Id == l.ReceiptId && r.PurchaseOrderId == order.Id))).Select(x => x.CompletedAtUtc).ToListAsync();
        if (corrections.Any(x => x > assessment.RecordedAtUtc) || returns.Any(x => x > assessment.RecordedAtUtc)) return Conflict(new { code = "REASSESS_AFTER_PHYSICAL_CHANGE_REQUIRED" });
        var result = await Preview(id) as OkObjectResult; if (result is null) return Conflict(new { code = "MATCHING_EVIDENCE_CHANGED" });
        var current = System.Text.Json.JsonSerializer.SerializeToElement(result.Value);
        using var prior = System.Text.Json.JsonDocument.Parse(assessment.SnapshotJson);
        if (current.GetProperty("status").GetString() != "MATCHED" || !prior.RootElement.TryGetProperty("policyVersion", out var priorPolicy) || current.GetProperty("policyVersion").GetInt32() != priorPolicy.GetInt32()) return Conflict(new { code = "MATCHING_EVIDENCE_CHANGED" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        invoice.Version++; order.Version++;
        var approval = new LocalMatchApproval { SupplierInvoiceId = id, MatchCaseId = assessmentId, InvoiceVersion = invoice.Version, ApprovedBy = actor.UserId, EvidenceReference = command.EvidenceReference }; db.LocalMatchApprovals.Add(approval);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = invoice.LegalEntityId, Actor = actor.UserId, Action = "LocalMatchIndependentlyApproved", AggregateId = id.ToString(), Detail = System.Text.Json.JsonSerializer.Serialize(new { approval.Id, assessmentId, command.EvidenceReference, financeEffect = "NONE", authority = "PROCUREMENT_LOCAL" }) });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { approval.Id, invoiceVersion = invoice.Version, authority = "PROCUREMENT_LOCAL", financeEffect = "NONE" });
    }
}
public sealed record InvoiceCommand(string LegalEntityId, Guid PurchaseOrderId, string InvoiceNumber, string EvidenceReference, IReadOnlyList<InvoiceLineCommand> Lines);
public sealed record InvoiceLineCommand(Guid PurchaseOrderLineId, decimal Quantity, long UnitPriceMinor);
public sealed record AllocationCommand(int ExpectedVersion, IReadOnlyList<AllocationLineCommand> Lines);
public sealed record AllocationLineCommand(Guid ReceiptLineId, Guid InvoiceLineId, decimal Quantity);
public sealed record ReallocationCommand(int ExpectedVersion, string Reason, string EvidenceReference, IReadOnlyList<AllocationLineCommand> Lines);
public sealed record MatchingAssessment(int ExpectedVersion, string EvidenceReference);
public sealed record LocalMatchDecision(int ExpectedVersion, string EvidenceReference);
