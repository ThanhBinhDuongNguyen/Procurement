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

[ApiController, Route("internal/contracts/H09/events")]
[Authorize(AuthenticationSchemes = IntegrationAuthenticationHandler.SchemeName, Roles = "Integration")]
public sealed class H09Controller(ProcurementDbContext db, ICurrentActor actor, ContractSchemas schemas) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive(JsonElement payload)
    {
        if (!schemas.Valid("H09", "request", JsonNode.Parse(payload.GetRawText()))) return BadRequest(new { code = "VALIDATION_ERROR" });
        var entity = payload.GetProperty("legalEntityId").GetString()!; var data = payload.GetProperty("data");
        if (User.FindFirst("source")?.Value != "WMS" || payload.GetProperty("source").GetString() != "WMS" || payload.GetProperty("target").GetString() != "PROC" || !actor.LegalEntities.Contains(entity)) return Forbid();
        if (!decimal.TryParse(data.GetProperty("qty").GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0) return BadRequest(new { code = "QUANTITY_INVALID" });
        var rma = data.GetProperty("rmaId").GetString()!; var qc = data.GetProperty("qcId").GetString()!;
        var key = JsonSerializer.Serialize(new { rma, qc }); var recordScope = "H09:" + entity; var hash = IdempotencyFilter.Hash(payload);
        await using var tx = await db.Database.BeginTransactionAsync();
        var prior = await db.IdempotencyRecords.SingleOrDefaultAsync(x => x.Scope == recordScope && x.Key == key);
        if (prior is not null) return prior.PayloadHash == hash ? Content(prior.ResponseJson, "application/json") : Conflict(new { code = "IDEMPOTENCY_CONFLICT" });
        Guid? lineId = null;
        var status = data.GetProperty("defectParty").GetString() == "VENDOR" ? "WaitingEvidence" : "RecordedNonVendor";
        if (status == "WaitingEvidence" && data.TryGetProperty("poLineId", out var sourceLine) && data.TryGetProperty("vendorId", out var vendor))
        {
            if (!Guid.TryParse(sourceLine.GetString(), out var id)) return BadRequest(new { code = "PO_LINE_MAPPING_REQUIRED" });
            var line = await db.PurchaseOrderLines.SingleOrDefaultAsync(x => x.Id == id && db.PurchaseOrders.Any(o => o.Id == x.PurchaseOrderId && o.LegalEntityId == entity));
            if (line is null) return NotFound();
            var order = await db.PurchaseOrders.SingleAsync(x => x.Id == line.PurchaseOrderId);
            if (!User.FindAll("warehouse").Any(x => x.Value == order.WarehouseId)) return Forbid();
            if (order.Status is OrderStatus.Draft or OrderStatus.Cancelled) return Conflict(new { code = "ORDER_STATE_CONFLICT" });
            var supplier = await db.Suppliers.SingleOrDefaultAsync(x => x.Id == order.SupplierId && x.LegalEntityId == entity);
            if (supplier?.Code != vendor.GetString() || line.SkuId != data.GetProperty("skuId").GetString()) return Conflict(new { code = "VENDOR_SKU_MISMATCH" });
            var claimed = await ClaimedQuantity(id);
            if (claimed + quantity > line.AcceptedQuantity) return Conflict(new { code = "VENDOR_CLAIM_QUANTITY_EXCEEDED" });
            var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == entity && x.WarehouseId == order.WarehouseId);
            if (authority is null || authority.Frozen || authority.Mode != "Connected" || authority.Writer != "WMS") return Conflict(new { code = "SOURCE_WRITER_LOCKED" });
            authority.Version++; order.Version++; if (order.Status == OrderStatus.Closed) order.Status = OrderStatus.Open; lineId = line.Id; status = "OpenVendorClaim";
        }
        var value = new VendorDefectCase { LegalEntityId = entity, RmaId = rma, QcId = qc, PurchaseOrderLineId = lineId, Quantity = quantity, Status = status, EvidenceReference = data.GetProperty("evidenceRef").GetString()!, PayloadJson = payload.GetRawText(), OccurredAtUtc = payload.GetProperty("occurredAt").GetDateTimeOffset() };
        db.VendorDefectCases.Add(value);
        if (status == "WaitingEvidence") db.ExceptionCases.Add(new ExceptionCase { LegalEntityId = entity, ReferenceId = value.Id.ToString(), ReasonCode = "WAITING_VENDOR_MAPPING", Owner = actor.UserId, Evidence = value.EvidenceReference, Status = ExceptionStatus.WaitingExternal });
        var ack = JsonSerializer.Serialize(new { messageId = payload.GetProperty("messageId").GetString(), contractId = "H09", schemaVersion = 2, correlationId = payload.GetProperty("correlationId").GetString(), processedAt = DateTime.UtcNow.ToString("O"), outcome = "ACCEPTED", data = new { caseId = value.Id.ToString() } });
        if (!schemas.Valid("H09", "response", JsonNode.Parse(ack))) throw new InvalidOperationException("Invalid H09 ACK.");
        db.InboxMessages.Add(new InboxMessage { ContractId = "H09", Scope = entity, MessageKey = key });
        db.IdempotencyRecords.Add(new IdempotencyRecord { Scope = recordScope, Key = key, PayloadHash = hash, ResponseJson = ack });
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = entity, Actor = actor.UserId, Action = "ReturnQcDispositionReceived", AggregateId = value.Id.ToString(), Detail = status });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Content(ack, "application/json");
    }

    // Local adapter extension. It does not change the agreed H09 event schema.
    [HttpPost("/internal/contracts/H09/cases/{id:guid}/mapping")]
    public async Task<IActionResult> Map(Guid id, MapVendorDefect command)
    {
        if (User.FindFirst("source")?.Value != "WMS") return Forbid();
        if (string.IsNullOrWhiteSpace(command.VendorId) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "MAPPING_EVIDENCE_REQUIRED" });
        await using var tx = await db.Database.BeginTransactionAsync();
        var scopes = actor.LegalEntities.ToArray();
        var item = await db.VendorDefectCases.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        // Only the registered connector that supplied the original event may resolve its mapping.
        if (!await db.AuditEvents.AnyAsync(x => x.LegalEntityId == item.LegalEntityId && x.AggregateId == id.ToString() && x.Action == "ReturnQcDispositionReceived" && x.Actor == actor.UserId)) return Forbid();
        var hash = IdempotencyFilter.Hash(JsonSerializer.SerializeToElement(command));
        var line = await db.PurchaseOrderLines.SingleOrDefaultAsync(x => x.Id == command.PurchaseOrderLineId && db.PurchaseOrders.Any(o => o.Id == x.PurchaseOrderId && o.LegalEntityId == item.LegalEntityId));
        if (line is null) return NotFound();
        var order = await db.PurchaseOrders.SingleAsync(x => x.Id == line.PurchaseOrderId);
        if (!User.FindAll("warehouse").Any(x => x.Value == order.WarehouseId)) return Forbid();
        var prior = await db.VendorDefectMappings.SingleOrDefaultAsync(x => x.VendorDefectCaseId == id);
        if (prior is not null) return prior.PayloadHash == hash ? Ok(new { prior.Id, caseId = id, status = "OpenVendorClaim" }) : Conflict(new { code = "MAPPING_ALREADY_RECORDED" });
        if (item.Status != "WaitingEvidence" || item.PurchaseOrderLineId is not null) return Conflict(new { code = "MAPPING_STATE_CONFLICT" });
        if (order.Version != command.ExpectedOrderVersion || order.Status is OrderStatus.Draft or OrderStatus.Cancelled) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        using var original = JsonDocument.Parse(item.PayloadJson);
        var data = original.RootElement.GetProperty("data");
        var supplier = await db.Suppliers.SingleOrDefaultAsync(x => x.Id == order.SupplierId && x.LegalEntityId == item.LegalEntityId);
        if (supplier?.Code != command.VendorId || line.SkuId != data.GetProperty("skuId").GetString() || data.TryGetProperty("vendorId", out var vendor) && vendor.GetString() != command.VendorId || data.TryGetProperty("poLineId", out var sourceLine) && sourceLine.GetString() != line.Id.ToString()) return Conflict(new { code = "VENDOR_SKU_MISMATCH" });
        if (await ClaimedQuantity(line.Id) + item.Quantity > line.AcceptedQuantity) return Conflict(new { code = "VENDOR_CLAIM_QUANTITY_EXCEEDED" });
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == item.LegalEntityId && x.WarehouseId == order.WarehouseId);
        if (authority is null || authority.Frozen || authority.Mode != "Connected" || authority.Writer != "WMS") return Conflict(new { code = "SOURCE_WRITER_LOCKED" });
        var mapping = new VendorDefectMapping { VendorDefectCaseId = id, PurchaseOrderLineId = line.Id, MappedBy = actor.UserId, EvidenceReference = command.EvidenceReference, PayloadHash = hash };
        db.VendorDefectMappings.Add(mapping); authority.Version++; order.Version++; if (order.Status == OrderStatus.Closed) order.Status = OrderStatus.Open;
        var exception = await db.ExceptionCases.SingleOrDefaultAsync(x => x.LegalEntityId == item.LegalEntityId && x.ReferenceId == id.ToString() && x.ReasonCode == "WAITING_VENDOR_MAPPING");
        if (exception is not null)
        {
            exception.Status = ExceptionStatus.PendingClosure; exception.ClosureRequestedBy = actor.UserId; exception.VerifiedOutcomeReference = mapping.Id.ToString(); exception.Evidence = command.EvidenceReference; exception.Version++;
            db.ExceptionActivities.Add(new ExceptionActivity { ExceptionCaseId = exception.Id, Actor = actor.UserId, Action = "MappingReceived", Evidence = command.EvidenceReference, OutcomeReference = mapping.Id.ToString() });
        }
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "VendorDefectMapped", AggregateId = id.ToString(), Detail = JsonSerializer.Serialize(new { mapping.Id, command }) });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { mapping.Id, caseId = id, status = "OpenVendorClaim" });
    }

    private async Task<decimal> ClaimedQuantity(Guid lineId) => (await db.VendorDefectCases.Where(x => x.PurchaseOrderLineId == lineId && x.Status == "OpenVendorClaim" || db.VendorDefectMappings.Any(m => m.VendorDefectCaseId == x.Id && m.PurchaseOrderLineId == lineId)).Select(x => x.Quantity).ToListAsync()).Sum();
}
public sealed record MapVendorDefect(int ExpectedOrderVersion, Guid PurchaseOrderLineId, string VendorId, string EvidenceReference);
