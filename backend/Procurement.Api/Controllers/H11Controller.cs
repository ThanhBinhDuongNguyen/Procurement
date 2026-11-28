using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Security;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Authorize(AuthenticationSchemes = IntegrationAuthenticationHandler.SchemeName, Roles = "Integration")]
public sealed class H11Controller(ProcurementDbContext db, ICurrentActor actor, ContractSchemas schemas) : ControllerBase
{
    // Proposed adapter endpoint: Finance must register this evidence transport before live integration.
    [HttpPost("internal/finance/payable-evidence")]
    public async Task<IActionResult> Register(PayableEvidenceCommand command)
    {
        if (User.FindFirst("source")?.Value != "FIN" || !actor.LegalEntities.Contains(command.LegalEntityId)) return Forbid();
        if (command.SourceVersion < 1 || command.OpenMinor < 0 || string.IsNullOrWhiteSpace(command.PayableId) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "PAYABLE_EVIDENCE_INVALID" });
        await using var tx = await db.Database.BeginTransactionAsync();
        var invoice = await db.SupplierInvoices.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == command.InvoiceId && x.LegalEntityId == command.LegalEntityId);
        if (invoice is null) return NotFound();
        if (invoice.Currency != command.Currency || command.OpenMinor > invoice.Lines.Sum(x => x.Quantity * x.UnitPriceMinor)) return Conflict(new { code = "CURRENCY_OR_OBLIGATION_MISMATCH" });
        var existing = await db.FinancePayableEvidence.SingleOrDefaultAsync(x => x.LegalEntityId == command.LegalEntityId && x.PayableId == command.PayableId);
        if (existing is not null)
        {
            if (existing.SourceVersion == command.SourceVersion && existing.SupplierInvoiceId == command.InvoiceId && existing.OriginalOpenMinor == command.OpenMinor && existing.EvidenceReference == command.EvidenceReference) return Ok(new { existing.Id, existing.Version });
            return Conflict(new { code = "PAYABLE_RECONCILIATION_REQUIRED" });
        }
        var evidence = new FinancePayableEvidence { LegalEntityId = command.LegalEntityId, PayableId = command.PayableId, SupplierInvoiceId = command.InvoiceId, Currency = command.Currency, OriginalOpenMinor = command.OpenMinor, RemainingMinor = command.OpenMinor, SourceVersion = command.SourceVersion, EvidenceReference = command.EvidenceReference };
        db.FinancePayableEvidence.Add(evidence);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = command.LegalEntityId, Actor = actor.UserId, Action = "PayableEvidenceReceived", AggregateId = evidence.Id.ToString(), Detail = command.EvidenceReference });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { evidence.Id, evidence.Version });
    }

    [HttpPost("internal/contracts/H11/events")]
    public async Task<IActionResult> Receive(JsonElement payload)
    {
        if (!schemas.Valid("H11", "request", JsonNode.Parse(payload.GetRawText()))) return BadRequest(new { code = "VALIDATION_ERROR" });
        var entity = payload.GetProperty("legalEntityId").GetString()!; var data = payload.GetProperty("data");
        if (User.FindFirst("source")?.Value != "FIN" || payload.GetProperty("source").GetString() != "FIN" || payload.GetProperty("target").GetString() != "PROC" || data.GetProperty("legalEntityId").GetString() != entity || !actor.LegalEntities.Contains(entity)) return Forbid();
        var memo = data.GetProperty("memoId").GetString()!; var status = data.GetProperty("status").GetString()!;
        var key = JsonSerializer.Serialize(new { memo, status }); var recordScope = "H11:" + entity; var hash = IdempotencyFilter.Hash(payload);
        await using var tx = await db.Database.BeginTransactionAsync();
        var previous = await db.IdempotencyRecords.SingleOrDefaultAsync(x => x.Scope == recordScope && x.Key == key);
        if (previous is not null) return previous.PayloadHash == hash ? Content(previous.ResponseJson, "application/json") : Conflict(new { code = "IDEMPOTENCY_CONFLICT" });
        if (!data.GetProperty("amountMinor").TryGetInt64(out var amount) || amount <= 0) return BadRequest(new { code = "AMOUNT_INVALID" });
        var payableId = data.GetProperty("payableId").GetString();
        var evidence = await db.FinancePayableEvidence.SingleOrDefaultAsync(x => x.LegalEntityId == entity && x.PayableId == payableId);
        if (evidence is null) return UnprocessableEntity(new { code = "WAITING_PAYABLE_EVIDENCE" });
        var invoice = await db.SupplierInvoices.SingleAsync(x => x.Id == evidence.SupplierInvoiceId);
        var supplier = await db.Suppliers.SingleOrDefaultAsync(x => x.Id == invoice.SupplierId && x.LegalEntityId == entity);
        if (supplier?.Code != data.GetProperty("vendorId").GetString() || evidence.Currency != data.GetProperty("currency").GetString()) return Conflict(new { code = "VENDOR_CURRENCY_MISMATCH" });
        var sourceCase = data.GetProperty("sourceCaseId").GetString()!;
        if (!Guid.TryParse(sourceCase, out var caseId)) return UnprocessableEntity(new { code = "WAITING_SOURCE_CASE_MAPPING" });
        var defect = await db.VendorDefectCases.SingleOrDefaultAsync(x => x.Id == caseId && x.LegalEntityId == entity);
        if (defect is not null)
        {
            var lineId = await VendorDefectObligations.LineIdAsync(db, defect);
            var line = await db.PurchaseOrderLines.SingleOrDefaultAsync(x => x.Id == lineId && x.PurchaseOrderId == invoice.PurchaseOrderId);
            if (line is null || !await db.SupplierInvoiceLines.AnyAsync(x => x.SupplierInvoiceId == invoice.Id && x.PurchaseOrderLineId == line.Id)) return UnprocessableEntity(new { code = "WAITING_SOURCE_CASE_MAPPING" });
            var obligation = defect.Quantity * line.UnitPriceMinor;
            var applied = (await db.VendorAdjustments.Where(x => x.LegalEntityId == entity && x.SourceCaseId == sourceCase && x.Status == "APPLIED").Select(x => x.AmountMinor).ToListAsync()).Sum(x => (decimal)x);
            if (obligation <= 0 || amount > obligation || status == "APPLIED" && applied + amount > obligation) return Conflict(new { code = "VENDOR_CASE_CREDIT_EXCEEDED" });
        }
        else if (!await db.FinanceMatchProjections.AnyAsync(x => x.Id == caseId && x.LegalEntityId == entity && x.SupplierInvoiceId == invoice.Id)) return UnprocessableEntity(new { code = "WAITING_SOURCE_CASE_MAPPING" });
        var approval = data.GetProperty("approvalRef").GetString()!;
        var events = await db.VendorAdjustments.Where(x => x.LegalEntityId == entity && x.MemoId == memo).ToListAsync();
        if (events.Any(x => x.PayableEvidenceId != evidence.Id || x.AmountMinor != amount || x.ApprovalReference != approval || x.SourceCaseId != sourceCase)) return Conflict(new { code = "MEMO_CHANGED" });
        if (events.Any(x => x.Status is "APPLIED" or "DISPUTED")) return Conflict(new { code = "MEMO_TERMINAL" });
        if (status == "APPLIED")
        {
            if (!events.Any(x => x.Status == "APPROVED")) return Conflict(new { code = "APPROVAL_REQUIRED" });
            if (amount > evidence.RemainingMinor) return UnprocessableEntity(new { code = "OPEN_OBLIGATION_EXCEEDED" });
            evidence.RemainingMinor -= amount; evidence.Version++;
            db.CreditNoteReferences.Add(new CreditNoteReference { LegalEntityId = entity, MemoId = memo, PayableEvidenceId = evidence.Id, AppliedMinor = amount });
        }
        var adjustment = new VendorAdjustment { LegalEntityId = entity, MemoId = memo, Status = status, ApprovalReference = approval, SourceCaseId = sourceCase, PayableEvidenceId = evidence.Id, AmountMinor = amount, PayloadJson = payload.GetRawText() };
        db.VendorAdjustments.Add(adjustment);
        var ack = JsonSerializer.Serialize(new { messageId = payload.GetProperty("messageId").GetString(), contractId = "H11", schemaVersion = 2, correlationId = payload.GetProperty("correlationId").GetString(), processedAt = DateTime.UtcNow.ToString("O"), outcome = "ACCEPTED", data = new { claimRef = adjustment.Id.ToString() } });
        if (!schemas.Valid("H11", "response", JsonNode.Parse(ack))) throw new InvalidOperationException("Invalid H11 ACK.");
        db.InboxMessages.Add(new InboxMessage { ContractId = "H11", Scope = entity, MessageKey = key });
        db.IdempotencyRecords.Add(new IdempotencyRecord { Scope = recordScope, Key = key, PayloadHash = hash, ResponseJson = ack });
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = entity, Actor = actor.UserId, Action = "VendorAdjustment" + status, AggregateId = adjustment.Id.ToString(), Detail = approval });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Content(ack, "application/json");
    }
}
public sealed record PayableEvidenceCommand(string LegalEntityId, string PayableId, Guid InvoiceId, string Currency, long OpenMinor, int SourceVersion, string EvidenceReference);
