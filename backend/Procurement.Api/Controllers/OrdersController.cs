using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/orders")]
public sealed class OrdersController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null)
    {
        actor.RequireLegalEntity(legalEntityId);
        if (page < 1 || pageSize is < 1 or > 100) return BadRequest(new { code = "PAGINATION_INVALID" });
        var query = db.VisibleOrders(actor).AsNoTracking().Where(x => x.LegalEntityId == legalEntityId);
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim(); query = query.Where(x => x.Code.Contains(term)); }
        var count = await query.CountAsync();
        var rows = await query.OrderBy(x => x.Code).Skip((page - 1) * pageSize).Take(pageSize).Select(x => new { x.Id, x.Code, x.Status, x.Version, x.WarehouseId, x.Currency, x.SupplierId, x.PaymentTerms, x.AllowsAdvance }).ToListAsync();
        return Ok(new { items = rows, total = count, page, pageSize });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var order = await db.VisibleOrders(actor).AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (order is null) return NotFound();
        return Ok(new { order.Id, order.Code, order.LegalEntityId, order.Currency, order.SupplierId, order.WarehouseId, order.Status, order.Version, order.PaymentTerms, order.AllowsAdvance,
            lines = order.Lines.Select(x => new { x.Id, x.PurchaseRequestLineId, x.SkuId, x.Uom,
                orderedQuantity = x.OrderedQuantity.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
                cancelledQuantity = x.CancelledQuantity.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
                acceptedQuantity = x.AcceptedQuantity.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
                returnedAcceptedQuantity = x.ReturnedAcceptedQuantity.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
                netAcceptedQuantity = x.NetAcceptedQuantity.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
                rejectedQuantity = x.RejectedQuantity.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
                openQuantity = x.OpenQuantity.ToString("G29", System.Globalization.CultureInfo.InvariantCulture), unitPriceMinor = x.UnitPriceMinor.ToString(System.Globalization.CultureInfo.InvariantCulture) }) });
    }
    [HttpPost]
    public async Task<IActionResult> Create(CreateOrder command)
    {
        actor.RequireLegalEntity(command.LegalEntityId); actor.RequireRole(ProcurementRoles.Buyer); actor.RequireWarehouse(command.WarehouseId);
        if (string.IsNullOrWhiteSpace(command.Code) || string.IsNullOrWhiteSpace(command.WarehouseId) || string.IsNullOrWhiteSpace(command.Currency) || command.Lines.Count == 0 || command.Lines.Any(x => x.Quantity <= 0 || x.UnitPriceMinor < 0 || x.PurchaseRequestLineId is null)) return BadRequest(new { code = "INVALID_ORDER_LINES" });
        await using var tx = await CommandTransaction.BeginAsync(db);
        if (!await SourceWriteGuard.AllowAsync(db, command.LegalEntityId, command.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        var supplier = await db.Suppliers.SingleOrDefaultAsync(x => x.Id == command.SupplierId && x.LegalEntityId == command.LegalEntityId);
        if (supplier is null) return NotFound();
        if (supplier.Status != SupplierStatus.Verified) return UnprocessableEntity(new { code = "SUPPLIER_NOT_VERIFIED" });
        var requests = new Dictionary<Guid, PurchaseRequest>();
        foreach (var group in command.Lines.GroupBy(x => x.PurchaseRequestLineId!.Value))
        {
            var source = await db.PurchaseRequestLines.SingleOrDefaultAsync(x => x.Id == group.Key);
            if (source is null) return NotFound();
            var request = await db.PurchaseRequests.SingleOrDefaultAsync(x => x.Id == source.PurchaseRequestId && x.LegalEntityId == command.LegalEntityId);
            if (request is null) return NotFound();
            if (request.Status != RequestStatus.Approved || request.Currency != command.Currency) return Conflict(new { code = "PR_NOT_APPROVED_OR_CURRENCY_MISMATCH" });
            if (group.Any(x => x.SkuId != source.SkuId || x.Uom != source.Uom || x.UnitPriceMinor != source.EstimatedUnitPriceMinor)) return Conflict(new { code = "REAPPROVAL_REQUIRED" });
            var existing = await db.PurchaseOrderLines.Where(x => x.PurchaseRequestLineId == source.Id && db.PurchaseOrders.Any(o => o.Id == x.PurchaseOrderId && o.Status != OrderStatus.Cancelled)).Select(x => new { x.OrderedQuantity, x.CancelledQuantity }).ToListAsync();
            if (existing.Sum(x => x.OrderedQuantity - x.CancelledQuantity) + group.Sum(x => x.Quantity) > source.RequestedQuantity) return Conflict(new { code = "PR_QUANTITY_EXCEEDED" });
            requests[request.Id] = request;
        }
        foreach (var request in requests.Values)
        {
            var commitment = await db.BudgetCommitments.SingleOrDefaultAsync(x => x.PurchaseRequestId == request.Id);
            if (commitment?.ReleasedMinor > 0)
            {
                var ids = await db.PurchaseRequestLines.Where(x => x.PurchaseRequestId == request.Id).Select(x => x.Id).ToListAsync();
                var amount = command.Lines.Where(x => x.PurchaseRequestLineId != null && ids.Contains(x.PurchaseRequestLineId.Value)).Sum(x => x.Quantity * x.UnitPriceMinor);
                if (amount != decimal.Truncate(amount) || amount > long.MaxValue) return BadRequest(new { code = "ORDER_AMOUNT_INVALID" });
                var reserve = Math.Min(commitment.ReleasedMinor, (long)amount);
                var budget = await db.BudgetPolicies.SingleAsync(x => x.Id == commitment.BudgetPolicyId);
                if (budget.LimitMinor - budget.CommittedMinor < reserve) return UnprocessableEntity(new { code = "BUDGET_INSUFFICIENT" });
                budget.CommittedMinor += reserve; budget.Version++; commitment.ReleasedMinor -= reserve;
            }
            request.Version++;
        }
        var skuIds = command.Lines.Select(x => x.SkuId).Distinct().ToArray();
        var serialSkus = await db.CatalogItems.Where(x => x.LegalEntityId == command.LegalEntityId && skuIds.Contains(x.SkuId) && x.SerialRequired).Select(x => x.SkuId).ToListAsync();
        if (string.IsNullOrWhiteSpace(command.PaymentTerms)) return BadRequest(new { code = "PAYMENT_TERMS_REQUIRED" });
        var order = new PurchaseOrder { LegalEntityId = command.LegalEntityId, Code = command.Code.Trim(), SupplierId = supplier.Id, WarehouseId = command.WarehouseId, Currency = command.Currency, PaymentTerms = command.PaymentTerms.Trim(), AllowsAdvance = command.AllowsAdvance };
        order.Lines.AddRange(command.Lines.Select(x => new PurchaseOrderLine { PurchaseOrderId = order.Id, PurchaseRequestLineId = x.PurchaseRequestLineId, SkuId = x.SkuId, Uom = x.Uom, OrderedQuantity = x.Quantity, UnitPriceMinor = x.UnitPriceMinor, SerialRequired = serialSkus.Contains(x.SkuId), SourceLineCode = x.SourceLineCode }));
        db.PurchaseOrders.Add(order);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, Actor = actor.UserId, Action = "PurchaseOrderCreated", AggregateId = order.Id.ToString(), Detail = order.Code });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Created($"{Request.Path}/{order.Id}", new { order.Id, order.Code, order.Status, order.Version });
    }
    [HttpPost("{id:guid}/issue")]
    public async Task<IActionResult> Issue(Guid id, VersionCommand command)
    {
        await using var tx = await CommandTransaction.BeginAsync(db);
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && actor.LegalEntities.Contains(x.LegalEntityId));
        if (order is null) return NotFound();
        actor.RequireRole(ProcurementRoles.Buyer);
        if (order.Version != command.ExpectedVersion || order.Status != OrderStatus.Draft) return Problem(statusCode: 409, title: "VERSION_OR_STATE_CONFLICT");
        if (string.IsNullOrWhiteSpace(order.PaymentTerms)) return BadRequest(new { code = "PAYMENT_TERMS_REQUIRED" });
        if (await db.OrderAmendments.AnyAsync(x => x.PurchaseOrderId == id && x.Status == "PendingApproval" && x.OrderVersion == order.Version)) return Conflict(new { code = "AMENDMENT_REVIEW_PENDING" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        var supplier = await db.Suppliers.SingleOrDefaultAsync(x => x.Id == order.SupplierId && x.LegalEntityId == order.LegalEntityId);
        if (supplier?.Status != SupplierStatus.Verified) return UnprocessableEntity(new { code = "SUPPLIER_NOT_VERIFIED" });
        if (order.Lines.Count == 0 || order.Lines.Any(x => x.OrderedQuantity <= 0 || x.UnitPriceMinor < 0)) return Problem(statusCode: 400, title: "INVALID_ORDER_LINES");
        if (order.Lines.Any(x => x.UnitPriceMinor == 0)) return UnprocessableEntity(new { code = "PRICE_CONFIRMATION_REQUIRED" });
        order.Status = OrderStatus.Issued;
        order.Version++;
        order.IssuedVersion = order.Version;
        var payload = PurchaseOrderContract.Serialize(order, supplier.Code, HttpContext.TraceIdentifier, DateTimeOffset.UtcNow);
        db.OutboxMessages.Add(new OutboxMessage { LegalEntityId = order.LegalEntityId, ContractId = "H01", BusinessKey = $"{order.Id}:{order.Version}:{order.WarehouseId}", PayloadJson = payload });
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, Actor = actor.UserId, Action = "PurchaseOrderIssued", AggregateId = order.Id.ToString(), Detail = order.Code });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { order.Id, order.Status, order.Version });
    }
    [HttpPost("{id:guid}/close")]
    public async Task<IActionResult> Close(Guid id, CloseOrderCommand command)
    {
        actor.RequireRole(ProcurementRoles.Buyer);
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (order is null) return NotFound();
        if (order.Version != command.ExpectedVersion || order.Status is not (OrderStatus.Issued or OrderStatus.Open or OrderStatus.PartiallyReceived)) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Reason) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "CLOSURE_EVIDENCE_REQUIRED" });
        if (await db.PurchaseAdvances.AnyAsync(x => x.PurchaseOrderId == id && x.Status == "PendingApproval")) return Conflict(new { code = "ADVANCE_REVIEW_PENDING" });
        if (await AdvanceObligations.UnappliedAsync(db, id) > 0) return Conflict(new { code = "ADVANCE_UNAPPLIED" });
        if (await db.PurchaseAdvances.AnyAsync(x => x.PurchaseOrderId == id && x.Status == "Approved")) return Conflict(new { code = "ADVANCE_AUTHORIZATION_OPEN" });
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == order.LegalEntityId && x.WarehouseId == order.WarehouseId);
        if (authority?.Frozen == true) return Conflict(new { code = "SOURCE_FROZEN" });
        if (order.Lines.Any(x => x.OpenQuantity != 0)) return Conflict(new { code = "OPEN_QUANTITY_REMAINS" });
        if (await db.OrderCancellations.AnyAsync(x => x.PurchaseOrderId == id && x.Status == "PendingApproval" && x.OrderVersion == order.Version) || await db.ReceiptCorrections.AnyAsync(x => x.Status == "PendingApproval" && x.OrderVersion == order.Version && db.Receipts.Any(r => r.Id == x.OriginalReceiptId && r.PurchaseOrderId == id))) return Conflict(new { code = "PENDING_DOCUMENT_REVIEW" });
        var lineIds = order.Lines.Select(x => x.Id).ToArray();
        if (authority?.Mode != "Connected" && await db.ReceiptLines.AnyAsync(x => lineIds.Contains(x.PurchaseOrderLineId) && !x.Superseded && x.RejectedQuantity > x.ReturnedRejectedQuantity && (!db.ReceiptDefectDispositions.Any(d => d.ReceiptLineId == x.Id) || db.ReceiptDefectDispositions.Any(d => d.ReceiptLineId == x.Id && d.Disposition == "ReturnToSupplier")))) return Conflict(new { code = "QC_DEFECT_DISPOSITION_REMAINS" });
        var orderReference = order.Id.ToString();
        if (await db.ExceptionCases.AnyAsync(x => x.LegalEntityId == order.LegalEntityId && (x.ReferenceId == orderReference || x.ReferenceId == order.Code) && x.Status != ExceptionStatus.Closed)) return Conflict(new { code = "OPEN_EXCEPTION_REMAINS" });
        if (await VendorDefectObligations.HasOpenAsync(db, lineIds)) return Conflict(new { code = "OPEN_VENDOR_CLAIM_REMAINS" });
        if (await db.SupplierReturns.AnyAsync(x => x.Status == "Proposed" && db.ReceiptLines.Any(r => r.Id == x.ReceiptLineId && lineIds.Contains(r.PurchaseOrderLineId)))) return Conflict(new { code = "OPEN_RETURN_REMAINS" });
        var invoices = await db.SupplierInvoices.Include(x => x.Lines).Where(x => x.PurchaseOrderId == id).ToListAsync();
        var receiptLineIds = await db.ReceiptLines.Where(x => lineIds.Contains(x.PurchaseOrderLineId)).Select(x => x.Id).ToListAsync();
        var returns = await db.SupplierReturns.Where(x => receiptLineIds.Contains(x.ReceiptLineId) && x.Status == "Completed").ToListAsync();
        var lastAcceptedReturn = returns.Where(x => x.ReturnedAcceptedQuantity > 0).Select(x => x.CompletedAtUtc).Max();
        var corrections = await db.ReceiptCorrections.Where(x => x.Status == "Applied" && db.Receipts.Any(r => r.Id == x.OriginalReceiptId && r.PurchaseOrderId == id)).ToListAsync();
        var lastCorrection = corrections.Select(x => x.AppliedAtUtc).Max();
        foreach (var invoice in invoices)
        {
            var latest = await db.FinanceMatchProjections.Where(x => x.SupplierInvoiceId == invoice.Id).OrderByDescending(x => x.MatchVersion).FirstOrDefaultAsync();
            if (latest is null && authority?.Mode != "Connected")
            {
                var local = await db.LocalMatchApprovals.SingleOrDefaultAsync(x => x.SupplierInvoiceId == invoice.Id && x.InvoiceVersion == invoice.Version);
                if (local is null) return Conflict(new { code = "LOCAL_MATCH_REVIEW_REQUIRED" });
                if (lastAcceptedReturn is not null && local.RecordedAtUtc < lastAcceptedReturn || lastCorrection is not null && local.RecordedAtUtc < lastCorrection) return Conflict(new { code = "LOCAL_MATCH_AFTER_PHYSICAL_CHANGE_REQUIRED" });
                continue;
            }
            if (latest?.Status != "MATCHED") return Conflict(new { code = "INVOICE_MATCH_REMAINS" });
            if (lastAcceptedReturn is not null && latest.RecordedAtUtc < lastAcceptedReturn) return Conflict(new { code = "FINANCE_MATCH_AFTER_RETURN_REQUIRED" });
            if (lastCorrection is not null && latest.RecordedAtUtc < lastCorrection) return Conflict(new { code = "FINANCE_MATCH_AFTER_CORRECTION_REQUIRED" });
        }
        var invoiceLines = invoices.SelectMany(x => x.Lines).ToArray();
        if (order.Lines.Any(line => invoiceLines.Where(x => x.PurchaseOrderLineId == line.Id).Sum(x => x.Quantity) != line.NetAcceptedQuantity)) return Conflict(new { code = "INVOICE_COVERAGE_INCOMPLETE" });
        order.Status = OrderStatus.Closed; order.Version++;
        if (authority is not null) authority.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, Actor = actor.UserId, Action = "PurchaseOrderClosed", AggregateId = id.ToString(), Detail = System.Text.Json.JsonSerializer.Serialize(new { command.Reason, command.EvidenceReference }) });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { order.Id, order.Status, order.Version });
    }
}
public sealed record CloseOrderCommand(int ExpectedVersion, string Reason, string EvidenceReference);
public sealed record CreateOrder(string LegalEntityId, string Code, Guid SupplierId, string WarehouseId, string Currency, IReadOnlyList<CreateOrderLine> Lines, string PaymentTerms = "DueOnReceipt", bool AllowsAdvance = false);
public sealed record CreateOrderLine(string SkuId, string Uom, decimal Quantity, long UnitPriceMinor, Guid? PurchaseRequestLineId = null, string? SourceLineCode = null);
