using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/rfqs")]
public sealed class RfqsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    private const int MaxEvidenceBytes = 5 * 1024 * 1024;
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        var rows = await db.RequestForQuotations.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId)
            .Select(x => new { x.Id, x.Code, x.PurchaseRequestId, x.WarehouseId, x.Currency, x.DueAtUtc, x.Status, x.Version, quoteCount = x.Quotes.Count, x.PurchaseOrderId }).ToListAsync();
        return Ok(rows.OrderByDescending(x => x.DueAtUtc));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var item = await db.RequestForQuotations.AsNoTracking().Include(x => x.Lines).Include(x => x.Quotes).ThenInclude(x => x.Lines)
            .SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        var supplierIds = item.Quotes.Select(x => x.SupplierId).ToArray();
        var suppliers = await db.Suppliers.AsNoTracking().Where(x => supplierIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        var quoteIds = item.Quotes.Select(x => x.Id).ToArray();
        var attachments = (await db.RfqQuoteEvidence.AsNoTracking().Where(x => quoteIds.Contains(x.QuoteId))
            .Select(x => x.QuoteId).ToListAsync()).ToHashSet();
        var totals = item.Quotes.ToDictionary(x => x.Id, x => Total(item, x));
        return Ok(new { item.Id, item.Code, item.LegalEntityId, item.PurchaseRequestId, item.WarehouseId, item.Currency, item.CreatedBy, item.DueAtUtc, item.Status, item.Version, item.AwardedQuoteId, item.PurchaseOrderId, item.AwardedBy, item.AwardReason,
            lines = item.Lines.Select(x => new { x.Id, x.PurchaseRequestLineId, x.SkuId, x.Uom, quantity = Wire(x.Quantity), approvedUnitPriceMinor = x.ApprovedUnitPriceMinor.ToString(System.Globalization.CultureInfo.InvariantCulture) }),
            quotes = item.Quotes.Select(x => new { x.Id, x.SupplierId, supplierName = suppliers.GetValueOrDefault(x.SupplierId)?.Name, supplierCode = suppliers.GetValueOrDefault(x.SupplierId)?.Code, x.InvitedBy, x.InvitedAtUtc, x.SubmittedAtUtc, x.RecordedBy, x.EvidenceReference, x.PaymentTerms, x.LeadTimeDays, x.ValidUntilUtc, x.LogisticsCostMinor, x.OtherCostMinor, x.Version, totalCostMinor = ((long)totals[x.Id]).ToString(System.Globalization.CultureInfo.InvariantCulture), isExpired = x.ValidUntilUtc is null || x.ValidUntilUtc <= DateTimeOffset.UtcNow,
                hasEvidenceFile = attachments.Contains(x.Id),
                lines = x.Lines.Select(l => new { l.RequestForQuotationLineId, unitPriceMinor = l.UnitPriceMinor.ToString(System.Globalization.CultureInfo.InvariantCulture) }) }) });
    }

    [HttpGet("{id:guid}/quotes/{quoteId:guid}/evidence")]
    public async Task<IActionResult> DownloadEvidence(Guid id, Guid quoteId, CancellationToken ct)
    {
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Approver, ProcurementRoles.Admin);
        var scope = actor.LegalEntities.ToArray();
        var rfq = await db.RequestForQuotations.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == id && scope.Contains(x.LegalEntityId), ct);
        if (rfq is null) return NotFound();
        actor.RequireWarehouse(rfq.WarehouseId);
        var evidence = await (from document in db.RfqQuoteEvidence.AsNoTracking()
                              join quote in db.RfqQuotes.AsNoTracking() on document.QuoteId equals quote.Id
                              where document.QuoteId == quoteId && quote.RequestForQuotationId == id
                              select document).SingleOrDefaultAsync(ct);
        return evidence is null ? NotFound() :
            File(evidence.Content, "application/octet-stream", $"bao-gia-{quoteId:N}.{evidence.Extension}");
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateRfq command)
    {
        actor.RequireRole(ProcurementRoles.Buyer); actor.RequireLegalEntity(command.LegalEntityId); actor.RequireWarehouse(command.WarehouseId);
        if (string.IsNullOrWhiteSpace(command.Code) || string.IsNullOrWhiteSpace(command.WarehouseId) || command.DueAtUtc <= DateTimeOffset.UtcNow) return BadRequest(new { code = "RFQ_INVALID" });
        var request = await db.PurchaseRequests.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == command.PurchaseRequestId && x.LegalEntityId == command.LegalEntityId);
        if (request is null) return NotFound(new { code = "PURCHASE_REQUEST_NOT_FOUND" });
        if (request.Status != RequestStatus.Approved) return Conflict(new { code = "PR_NOT_APPROVED" });
        if (await db.RequestForQuotations.AnyAsync(x => x.LegalEntityId == command.LegalEntityId && x.Code == command.Code.Trim().ToUpperInvariant())) return Conflict(new { code = "RFQ_CODE_EXISTS" });
        var item = new RequestForQuotation { LegalEntityId = request.LegalEntityId, Code = command.Code.Trim().ToUpperInvariant(), PurchaseRequestId = request.Id, WarehouseId = command.WarehouseId.Trim(), Currency = request.Currency, CreatedBy = actor.UserId, DueAtUtc = command.DueAtUtc.ToUniversalTime() };
        item.Lines.AddRange(request.Lines.Select(x => new RequestForQuotationLine { RequestForQuotationId = item.Id, PurchaseRequestLineId = x.Id, SkuId = x.SkuId, Uom = x.Uom, Quantity = x.RequestedQuantity, ApprovedUnitPriceMinor = x.EstimatedUnitPriceMinor }));
        db.RequestForQuotations.Add(item);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "RfqCreated", AggregateId = item.Id.ToString(), Detail = $"{item.Code}; PR={request.Code}" });
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = item.Id }, new { item.Id, item.Code, item.Status, item.Version });
    }

    [HttpPost("{id:guid}/invitations")]
    public async Task<IActionResult> Invite(Guid id, InviteRfqSupplier command)
    {
        actor.RequireRole(ProcurementRoles.Buyer);
        var item = await db.RequestForQuotations.Include(x => x.Quotes).SingleOrDefaultAsync(x => x.Id == id && actor.LegalEntities.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        if (item.Status != RfqStatus.Open || item.DueAtUtc <= DateTimeOffset.UtcNow) return Conflict(new { code = "RFQ_CLOSED_OR_EXPIRED" });
        var supplier = await db.Suppliers.SingleOrDefaultAsync(x => x.Id == command.SupplierId && x.LegalEntityId == item.LegalEntityId);
        if (supplier is null) return NotFound(new { code = "SUPPLIER_NOT_FOUND" });
        if (supplier.Status != SupplierStatus.Verified) return UnprocessableEntity(new { code = "SUPPLIER_NOT_VERIFIED" });
        if (item.Quotes.Any(x => x.SupplierId == supplier.Id)) return Conflict(new { code = "SUPPLIER_ALREADY_INVITED" });
        var quote = new RfqQuote { RequestForQuotationId = item.Id, SupplierId = supplier.Id, InvitedBy = actor.UserId };
        db.RfqQuotes.Add(quote); item.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "RfqSupplierInvited", AggregateId = item.Id.ToString(), Detail = supplier.Code });
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = item.Id }, new { quote.Id, quote.SupplierId, quote.InvitedAtUtc, item.Version, emailSent = false });
    }

    [HttpPost("{id:guid}/quotes/{quoteId:guid}")]
    public async Task<IActionResult> SubmitQuote(Guid id, Guid quoteId, SubmitRfqQuote command)
    {
        actor.RequireRole(ProcurementRoles.Buyer);
        var item = await db.RequestForQuotations.Include(x => x.Lines).Include(x => x.Quotes).ThenInclude(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && actor.LegalEntities.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        if (item.Status != RfqStatus.Open || item.DueAtUtc <= DateTimeOffset.UtcNow) return Conflict(new { code = "RFQ_CLOSED_OR_EXPIRED" });
        var quote = item.Quotes.SingleOrDefault(x => x.Id == quoteId);
        if (quote is null) return NotFound();
        if (quote.SubmittedAtUtc is not null || quote.Version != command.ExpectedVersion) return Conflict(new { code = "QUOTE_VERSION_OR_STATE_CONFLICT" });
        if (command.EvidenceBase64 is null && string.IsNullOrWhiteSpace(command.EvidenceReference) ||
            command.EvidenceReference?.Length > 256 || string.IsNullOrWhiteSpace(command.PaymentTerms) || command.LeadTimeDays < 0 || command.ValidUntilUtc <= DateTimeOffset.UtcNow || command.LogisticsCostMinor < 0 || command.OtherCostMinor < 0 || command.Lines.Count != item.Lines.Count || command.Lines.Any(x => x.UnitPriceMinor < 0) || command.Lines.Select(x => x.RfqLineId).Distinct().Count() != item.Lines.Count || command.Lines.Any(x => item.Lines.All(l => l.Id != x.RfqLineId))) return BadRequest(new { code = "RFQ_QUOTE_INVALID" });
        RfqQuoteEvidence? evidence = null;
        if (command.EvidenceBase64 is not null)
        {
            actor.RequireWarehouse(item.WarehouseId);
            evidence = DecodeEvidence(quoteId, command.EvidenceBase64);
            if (evidence is null) return BadRequest(new { code = "RFQ_EVIDENCE_INVALID", detail = "Chọn tệp PDF, PNG hoặc JPG tối đa 5 MiB." });
        }
        quote.Lines.AddRange(command.Lines.Select(x => new RfqQuoteLine { RfqQuoteId = quote.Id, RequestForQuotationLineId = x.RfqLineId, UnitPriceMinor = x.UnitPriceMinor }));
        db.RfqQuoteLines.AddRange(quote.Lines);
        quote.RecordedBy = actor.UserId; quote.SubmittedAtUtc = DateTimeOffset.UtcNow; quote.EvidenceReference = string.IsNullOrWhiteSpace(command.EvidenceReference) ? "Tệp chứng từ báo giá" : command.EvidenceReference.Trim(); quote.PaymentTerms = command.PaymentTerms.Trim(); quote.LeadTimeDays = command.LeadTimeDays; quote.ValidUntilUtc = command.ValidUntilUtc.ToUniversalTime(); quote.LogisticsCostMinor = command.LogisticsCostMinor; quote.OtherCostMinor = command.OtherCostMinor; quote.Version++;
        decimal quoteTotal;
        try { quoteTotal = Total(item, quote); } catch (OverflowException) { return BadRequest(new { code = "RFQ_TCO_INVALID" }); }
        if (quoteTotal != decimal.Truncate(quoteTotal) || quoteTotal > long.MaxValue) return BadRequest(new { code = "RFQ_TCO_INVALID" });
        if (evidence is not null) db.RfqQuoteEvidence.Add(evidence);
        item.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "RfqQuoteRecorded", AggregateId = item.Id.ToString(), Detail = $"Quote={quote.Id}; evidence={quote.EvidenceReference}" });
        await db.SaveChangesAsync();
        return Ok(new { quote.Id, quote.Version, quote.SubmittedAtUtc, totalCostMinor = ((long)quoteTotal).ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }

    private static RfqQuoteEvidence? DecodeEvidence(Guid quoteId, string encoded)
    {
        if (encoded.Length == 0 || encoded.Length > (MaxEvidenceBytes + 2) / 3 * 4) return null;
        byte[] content;
        try { content = Convert.FromBase64String(encoded); }
        catch (FormatException) { return null; }
        if (content.Length > MaxEvidenceBytes) return null;

        var bytes = content.AsSpan();
        string? extension = bytes.StartsWith("%PDF-"u8) ? "pdf" :
            bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? "png" :
            bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }) ? "jpg" : null;
        return extension is null ? null : new RfqQuoteEvidence { QuoteId = quoteId, Extension = extension, Content = content };
    }

    [HttpPost("{id:guid}/award")]
    public async Task<IActionResult> Award(Guid id, AwardRfq command)
    {
        actor.RequireRole(ProcurementRoles.Approver, ProcurementRoles.Admin);
        await using var tx = await CommandTransaction.BeginAsync(db);
        var item = await db.RequestForQuotations.Include(x => x.Lines).Include(x => x.Quotes).ThenInclude(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && actor.LegalEntities.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        if (item.Status != RfqStatus.Open || item.Version != command.ExpectedVersion) return Conflict(new { code = "RFQ_VERSION_OR_STATE_CONFLICT" });
        if (actor.UserId == item.CreatedBy || string.IsNullOrWhiteSpace(command.Reason) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "INDEPENDENT_REVIEW_AND_EVIDENCE_REQUIRED" });
        var quote = item.Quotes.SingleOrDefault(x => x.Id == command.QuoteId);
        if (quote?.SubmittedAtUtc is null || quote.Lines.Count != item.Lines.Count) return Conflict(new { code = "QUOTE_NOT_SUBMITTED" });
        if (actor.UserId == quote.RecordedBy) return Forbid();
        if (quote.ValidUntilUtc <= DateTimeOffset.UtcNow) return Conflict(new { code = "QUOTE_EXPIRED" });
        var total = Total(item, quote);
        var lowerValid = item.Quotes.Where(x => x.SubmittedAtUtc is not null && x.ValidUntilUtc > DateTimeOffset.UtcNow && x.Lines.Count == item.Lines.Count).Any(x => Total(item, x) < total);
        if (lowerValid && string.IsNullOrWhiteSpace(command.Reason.Trim())) return BadRequest(new { code = "NON_LOWEST_AWARD_REASON_REQUIRED" });
        if (quote.LogisticsCostMinor != 0 || quote.OtherCostMinor != 0) return Conflict(new { code = "PO_ADDITIONAL_COST_CAPTURE_REQUIRED", detail = "PO hiện chưa hỗ trợ phân bổ logistics/chi phí khác. Ghi nhận báo giá được, nhưng không thể award cho đến khi các khoản này được đưa vào PO." });
        if (quote.Lines.Any(x => item.Lines.Single(l => l.Id == x.RequestForQuotationLineId).ApprovedUnitPriceMinor != x.UnitPriceMinor)) return Conflict(new { code = "REAPPROVAL_REQUIRED", detail = "Báo giá khác đơn giá PR đã duyệt; cần sửa và duyệt lại PR trước khi tạo PO." });
        var request = await db.PurchaseRequests.SingleAsync(x => x.Id == item.PurchaseRequestId && x.Status == RequestStatus.Approved);
        var supplier = await db.Suppliers.SingleAsync(x => x.Id == quote.SupplierId && x.Status == SupplierStatus.Verified);
        var commitment = await db.BudgetCommitments.SingleOrDefaultAsync(x => x.PurchaseRequestId == request.Id);
        if (commitment?.ReleasedMinor > 0)
        {
            var reserve = total >= commitment.ReleasedMinor ? commitment.ReleasedMinor : checked((long)total);
            var budget = await db.BudgetPolicies.SingleAsync(x => x.Id == commitment.BudgetPolicyId);
            if (budget.LimitMinor - budget.CommittedMinor < reserve) return UnprocessableEntity(new { code = "BUDGET_INSUFFICIENT" });
            budget.CommittedMinor += reserve; budget.Version++; commitment.ReleasedMinor -= reserve;
        }
        var warehouse = item.WarehouseId;
        if (!await SourceWriteGuard.AllowAsync(db, item.LegalEntityId, warehouse)) return Conflict(new { code = "SOURCE_FROZEN" });
        foreach (var line in item.Lines)
        {
            var allocated = await db.PurchaseOrderLines.Where(x => x.PurchaseRequestLineId == line.PurchaseRequestLineId && db.PurchaseOrders.Any(o => o.Id == x.PurchaseOrderId && o.Status != OrderStatus.Cancelled)).Select(x => new { x.OrderedQuantity, x.CancelledQuantity }).ToListAsync();
            if (allocated.Sum(x => x.OrderedQuantity - x.CancelledQuantity) + line.Quantity > line.Quantity) return Conflict(new { code = "PR_QUANTITY_EXCEEDED" });
        }
        var orderCode = $"PO-{item.Code}";
        if (await db.PurchaseOrders.AnyAsync(x => x.LegalEntityId == item.LegalEntityId && x.Code == orderCode)) return Conflict(new { code = "PURCHASE_ORDER_CODE_EXISTS" });
        var skuIds = item.Lines.Select(x => x.SkuId).Distinct().ToArray();
        var serialSkus = await db.CatalogItems.Where(x => x.LegalEntityId == item.LegalEntityId && skuIds.Contains(x.SkuId) && x.SerialRequired).Select(x => x.SkuId).ToListAsync();
        var order = new PurchaseOrder { LegalEntityId = item.LegalEntityId, Code = orderCode, SupplierId = supplier.Id, WarehouseId = warehouse, Currency = item.Currency, PaymentTerms = quote.PaymentTerms!, AllowsAdvance = false };
        order.Lines.AddRange(item.Lines.Select(line => new PurchaseOrderLine { PurchaseOrderId = order.Id, PurchaseRequestLineId = line.PurchaseRequestLineId, SkuId = line.SkuId, Uom = line.Uom, OrderedQuantity = line.Quantity, UnitPriceMinor = quote.Lines.Single(x => x.RequestForQuotationLineId == line.Id).UnitPriceMinor, SerialRequired = serialSkus.Contains(line.SkuId) }));
        db.PurchaseOrders.Add(order); request.Version++; item.Status = RfqStatus.Awarded; item.AwardedQuoteId = quote.Id; item.PurchaseOrderId = order.Id; item.AwardedBy = actor.UserId; item.AwardReason = $"{command.Reason.Trim()} | evidence: {command.EvidenceReference.Trim()}"; item.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "RfqAwardedAndPoCreated", AggregateId = item.Id.ToString(), Detail = $"Quote={quote.Id}; PO={order.Code}; TCO={total}; {item.AwardReason}" });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { item.Id, item.Status, item.Version, item.AwardedQuoteId, purchaseOrderId = order.Id, purchaseOrderCode = order.Code });
    }

    private static decimal Total(RequestForQuotation rfq, RfqQuote quote) => checked(quote.Lines.Sum(x => checked(rfq.Lines.Single(l => l.Id == x.RequestForQuotationLineId).Quantity * x.UnitPriceMinor)) + quote.LogisticsCostMinor + quote.OtherCostMinor);
    private static string Wire(decimal value) => value.ToString("G29", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record CreateRfq(string LegalEntityId, Guid PurchaseRequestId, string Code, string WarehouseId, DateTimeOffset DueAtUtc);
public sealed record InviteRfqSupplier(Guid SupplierId);
public sealed record SubmitRfqQuote(int ExpectedVersion, string? EvidenceReference, string PaymentTerms, int LeadTimeDays, DateTimeOffset ValidUntilUtc, long LogisticsCostMinor, long OtherCostMinor, IReadOnlyList<RfqQuotePrice> Lines, string? EvidenceBase64 = null);
public sealed record RfqQuotePrice(Guid RfqLineId, long UnitPriceMinor);
public sealed record AwardRfq(int ExpectedVersion, Guid QuoteId, string Reason, string EvidenceReference);
