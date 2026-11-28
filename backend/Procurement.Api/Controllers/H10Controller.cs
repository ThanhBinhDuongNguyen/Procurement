using System.Globalization;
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

[ApiController, Route("internal/contracts/H10/events")]
[Authorize(AuthenticationSchemes = IntegrationAuthenticationHandler.SchemeName, Roles = "Integration")]
public sealed class H10Controller(ProcurementDbContext db, ICurrentActor actor, ContractSchemas schemas) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive(JsonElement payload)
    {
        if (!schemas.Valid("H10", "request", JsonNode.Parse(payload.GetRawText()))) return BadRequest(new { code = "VALIDATION_ERROR" });
        var entity = payload.GetProperty("legalEntityId").GetString()!;
        if (User.FindFirst("source")?.Value != "FIN" || payload.GetProperty("source").GetString() != "FIN" || payload.GetProperty("target").GetString() != "PROC" || !actor.LegalEntities.Contains(entity)) return Forbid();
        var data = payload.GetProperty("data");
        if (!Guid.TryParse(data.GetProperty("invoiceId").GetString(), out var invoiceId)) return BadRequest(new { code = "INVOICE_ID_MAPPING_REQUIRED" });
        var matchId = data.GetProperty("matchId").GetString()!; var version = data.GetProperty("matchVersion").GetInt32();
        var key = JsonSerializer.Serialize(new { matchId, version }); var recordScope = "H10:" + entity;
        var hash = IdempotencyFilter.Hash(payload);
        await using var tx = await db.Database.BeginTransactionAsync();
        var previous = await db.IdempotencyRecords.SingleOrDefaultAsync(x => x.Scope == recordScope && x.Key == key);
        if (previous is not null) return previous.PayloadHash == hash ? Content(previous.ResponseJson, "application/json") : Conflict(new { code = "IDEMPOTENCY_CONFLICT" });
        var invoice = await db.SupplierInvoices.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == invoiceId && x.LegalEntityId == entity);
        if (invoice is null) return NotFound();
        var order = await db.PurchaseOrders.Include(x => x.Lines).SingleAsync(x => x.Id == invoice.PurchaseOrderId);
        if (order.Code != data.GetProperty("poId").GetString() || invoice.Currency != data.GetProperty("currency").GetString()) return Conflict(new { code = "PO_CURRENCY_MISMATCH" });
        var latest = await db.FinanceMatchProjections.Where(x => x.LegalEntityId == entity && x.MatchId == matchId).OrderByDescending(x => x.MatchVersion).FirstOrDefaultAsync();
        if (version != (latest?.MatchVersion ?? 0) + 1 || latest is not null && latest.SupplierInvoiceId != invoiceId) return Conflict(new { code = "VERSION_CONFLICT" });
        var status = data.GetProperty("status").GetString()!;
        if (status != "MATCHED" && (!data.TryGetProperty("reasonCode", out var reason) || string.IsNullOrWhiteSpace(reason.GetString()))) return BadRequest(new { code = "REASON_REQUIRED" });
        var inputs = data.GetProperty("lines").EnumerateArray().ToArray();
        if (inputs.Select(x => x.GetProperty("poLineId").GetString()).Distinct().Count() != inputs.Length || inputs.Length != invoice.Lines.Select(x => x.PurchaseOrderLineId).Distinct().Count()) return BadRequest(new { code = "LINE_COVERAGE_INVALID" });
        foreach (var input in inputs)
        {
            if (!Guid.TryParse(input.GetProperty("poLineId").GetString(), out var poLineId) || order.Lines.All(x => x.Id != poLineId)) return BadRequest(new { code = "PO_LINE_MISMATCH" });
            var invoiceLines = invoice.Lines.Where(x => x.PurchaseOrderLineId == poLineId).ToArray();
            if (invoiceLines.Length == 0) return BadRequest(new { code = "INVOICE_LINE_MISMATCH" });
            if (!decimal.TryParse(input.GetProperty("eligibleQty").GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var eligible) || !decimal.TryParse(input.GetProperty("invoicedQty").GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var invoiced)) return BadRequest(new { code = "QUANTITY_INVALID" });
            var lineIds = invoiceLines.Select(x => x.Id).ToArray();
            var allocations = await db.ReceiptInvoiceAllocations.Where(x => lineIds.Contains(x.SupplierInvoiceLineId)).ToListAsync();
            var receiptIds = allocations.Select(x => x.ReceiptLineId).Distinct().ToArray();
            var receipts = await db.ReceiptLines.Where(x => receiptIds.Contains(x.Id)).ToListAsync();
            if (status == "MATCHED")
            {
                var shared = await db.ReceiptInvoiceAllocations.Where(x => receiptIds.Contains(x.ReceiptLineId)).ToListAsync();
                if (receipts.Any(r => shared.Where(x => x.ReceiptLineId == r.Id).Sum(x => x.Quantity) > r.EligibleAcceptedQuantity)) return UnprocessableEntity(new { code = "RETURNED_QC_ALLOCATION_REVIEW" });
            }
            var providedRefs = input.GetProperty("grnLineIds").EnumerateArray().Select(x => x.GetString()!).ToArray();
            var expectedRefs = receipts.Select(x => x.SourceGrnLineId ?? x.Id.ToString()).ToArray();
            if (providedRefs.Distinct().Count() != providedRefs.Length || !providedRefs.Order().SequenceEqual(expectedRefs.Order()) || eligible != allocations.Sum(x => x.Quantity) || invoiced != invoiceLines.Sum(x => x.Quantity)) return Conflict(new { code = "GRN_ALLOCATION_MISMATCH" });
            var expectedMinor = eligible * order.Lines.Single(x => x.Id == poLineId).UnitPriceMinor;
            var variance = invoiceLines.Sum(x => x.Quantity * x.UnitPriceMinor) - expectedMinor;
            if (expectedMinor != input.GetProperty("eligibleMinor").GetDecimal() || variance != input.GetProperty("varianceMinor").GetDecimal()) return Conflict(new { code = "AMOUNT_MISMATCH" });
            if (status == "MATCHED" && (eligible != invoiced || variance != 0)) return UnprocessableEntity(new { code = "OUTSIDE_TOLERANCE_HOLD" });
        }
        var projection = new FinanceMatchProjection { LegalEntityId = entity, MatchId = matchId, MatchVersion = version, SupplierInvoiceId = invoiceId, Status = status, PayloadJson = payload.GetRawText(), OccurredAtUtc = payload.GetProperty("occurredAt").GetDateTimeOffset() };
        db.FinanceMatchProjections.Add(projection); invoice.Version++; order.Version++;
        var ack = JsonSerializer.Serialize(new { messageId = payload.GetProperty("messageId").GetString(), contractId = "H10", schemaVersion = 2, correlationId = payload.GetProperty("correlationId").GetString(), processedAt = DateTime.UtcNow.ToString("O"), outcome = "ACCEPTED", data = new { apCaseId = projection.Id.ToString() } });
        if (!schemas.Valid("H10", "response", JsonNode.Parse(ack))) throw new InvalidOperationException("Invalid H10 ACK.");
        db.InboxMessages.Add(new InboxMessage { ContractId = "H10", Scope = entity, MessageKey = key });
        db.IdempotencyRecords.Add(new IdempotencyRecord { Scope = recordScope, Key = key, PayloadHash = hash, ResponseJson = ack });
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = entity, Actor = actor.UserId, Action = "FinanceMatchReceived", AggregateId = projection.Id.ToString(), Detail = status });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Content(ack, "application/json");
    }
}
