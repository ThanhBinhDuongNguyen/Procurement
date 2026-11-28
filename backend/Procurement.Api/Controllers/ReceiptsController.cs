using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;
using System.Security.Cryptography;
using System.Text.Json;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/receipts")]
public sealed class ReceiptsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] Guid? purchaseOrderId = null)
    {
        actor.RequireLegalEntity(legalEntityId);
        if (page < 1 || pageSize is < 1 or > 100) return BadRequest(new { code = "PAGINATION_INVALID" });
        var query = db.Receipts.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (purchaseOrderId is not null) query = query.Where(x => x.PurchaseOrderId == purchaseOrderId);
        var count = await query.CountAsync();
        var rows = await query.OrderBy(x => x.GrnId).ThenBy(x => x.QcId).Skip((page - 1) * pageSize).Take(pageSize).Select(x => new { x.Id, x.GrnId, x.QcId, x.PurchaseOrderId, x.Status, lineCount = x.Lines.Count }).ToListAsync();
        return Ok(new { items = rows, total = count, page, pageSize });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var receipt = await db.Receipts.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (receipt is null) return NotFound();
        var order = await db.VisibleOrders(actor).AsNoTracking().SingleAsync(x => x.Id == receipt.PurchaseOrderId);
        var ids = receipt.Lines.Select(x => x.PurchaseOrderLineId).ToArray();
        var poLines = await db.PurchaseOrderLines.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        var receiptIds = receipt.Lines.Select(x => x.Id).ToArray();
        var serials = await db.ReceiptSerials.AsNoTracking().Where(x => receiptIds.Contains(x.ReceiptLineId)).ToListAsync();
        var serialIds = serials.Select(x => x.Id).ToArray();
        var dispositions = await db.SerialDeactivations.AsNoTracking().Where(x => serialIds.Contains(x.ReceiptSerialId)).ToDictionaryAsync(x => x.ReceiptSerialId);
        string Quantity(decimal value) => value.ToString("G29", System.Globalization.CultureInfo.InvariantCulture);
        return Ok(new { receipt.Id, receipt.LegalEntityId, receipt.GrnId, receipt.QcId, receipt.Status, receipt.PurchaseOrderId, poCode = order.Code, order.WarehouseId,
            lines = receipt.Lines.Select(x => new { x.Id, x.SourceGrnLineId, x.PurchaseOrderLineId, skuId = poLines[x.PurchaseOrderLineId].SkuId, uom = poLines[x.PurchaseOrderLineId].Uom,
                countedQty = Quantity(x.CountedQuantity), acceptedQty = Quantity(x.AcceptedQuantity), rejectedQty = Quantity(x.RejectedQuantity), eligibleAcceptedQty = Quantity(x.EligibleAcceptedQuantity), returnedAcceptedQty = Quantity(x.ReturnedAcceptedQuantity), returnedRejectedQty = Quantity(x.ReturnedRejectedQuantity), x.Superseded, x.EvidenceReference,
                serials = serials.Where(s => s.ReceiptLineId == x.Id).Select(s => s.Value).ToArray(), activeSerials = serials.Where(s => s.ReceiptLineId == x.Id && s.IsActive).Select(s => s.Value).ToArray(),
                serialHistory = serials.Where(s => s.ReceiptLineId == x.Id).Select(s => new { s.Id, s.Value, s.IsActive, disposition = dispositions.TryGetValue(s.Id, out var d) ? new { d.SupplierReturnId, d.ReceiptCorrectionId, d.EvidenceReference, d.RecordedBy, d.RecordedAtUtc } : null }) }) });
    }
    [HttpPost("qc-confirm")] public async Task<IActionResult> Confirm(QcCommand command)
    {
        actor.RequireLegalEntity(command.LegalEntityId); actor.RequireRole(ProcurementRoles.WarehouseQc); await using var tx = await CommandTransaction.BeginAsync(db);
        if (!await db.VisibleOrders(actor).AnyAsync(x => x.Id == command.PurchaseOrderId && x.LegalEntityId == command.LegalEntityId)) return NotFound();
        var key = JsonSerializer.Serialize(new[] { "ReceiptQc", command.GrnId, command.QcId });
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { command.LegalEntityId, command.GrnId, command.QcId, command.PurchaseOrderId, lines = command.Lines.OrderBy(x => x.PurchaseOrderLineId).Select(x => new { x.PurchaseOrderLineId, counted = x.Counted.ToString("G29", System.Globalization.CultureInfo.InvariantCulture), accepted = x.Accepted.ToString("G29", System.Globalization.CultureInfo.InvariantCulture), rejected = x.Rejected.ToString("G29", System.Globalization.CultureInfo.InvariantCulture), x.EvidenceReference }) })));
        if (command.Lines.Any(x => x.Serials?.Count > 0)) hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { hash, serials = command.Lines.OrderBy(x => x.PurchaseOrderLineId).Select(x => new { x.PurchaseOrderLineId, values = (x.Serials ?? []).Order(StringComparer.Ordinal).ToArray() }) })));
        var previous = await db.IdempotencyRecords.SingleOrDefaultAsync(x => x.Scope == command.LegalEntityId && x.Key == key);
        if (previous is not null)
        {
            if (previous.PayloadHash != hash) return Conflict(new { code = "IDEMPOTENCY_CONFLICT" });
            return Content(previous.ResponseJson, "application/json");
        }
        if (await db.InboxMessages.AnyAsync(x => x.ContractId == "H02" && x.Scope == command.LegalEntityId && x.MessageKey == $"{command.GrnId}:{command.QcId}")) return Conflict(new { code = "REPLAY_REQUIRES_REVIEW" });
        var order = await db.VisibleOrders(actor).Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == command.PurchaseOrderId); if (order is null) return NotFound(); if (order.LegalEntityId != command.LegalEntityId) return Forbid();
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == order.LegalEntityId && x.WarehouseId == order.WarehouseId);
        var connected = actor.Roles.Contains("Integration");
        if (connected ? authority is null || authority.Frozen || authority.Mode != "Connected" || authority.Writer != "WMS" : authority is not null && (authority.Frozen || authority.Mode != "Standalone" || authority.Writer != "Procurement")) return Conflict(new { code = "SOURCE_WRITER_LOCKED" });
        if (authority is not null) authority.Version++;
        ReceiptRules.Validate(order, command.Lines.Select(x => (x.PurchaseOrderLineId, x.Counted, x.Accepted, x.Rejected, x.EvidenceReference)).ToArray());
        var serialError = await ReceiptSerialEvidence.ValidateAsync(db, order.LegalEntityId, command.Lines.Select(x => (order.Lines.Single(p => p.Id == x.PurchaseOrderLineId), x.Accepted, x.Serials ?? (IReadOnlyList<string>)Array.Empty<string>())).ToArray());
        if (serialError is not null) return serialError == "SERIAL_ALREADY_RECEIVED" ? Conflict(new { code = serialError }) : UnprocessableEntity(new { code = serialError });
        var receipt = new Receipt { LegalEntityId = command.LegalEntityId, GrnId = command.GrnId, QcId = command.QcId, PurchaseOrderId = order.Id, Status = ReceiptStatus.QcConfirmed };
        foreach (var input in command.Lines)
        {
            var poLine = order.Lines.Single(x => x.Id == input.PurchaseOrderLineId);
            poLine.AcceptedQuantity += input.Accepted; poLine.RejectedQuantity += input.Rejected;
            receipt.Lines.Add(new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = poLine.Id, CountedQuantity = input.Counted, AcceptedQuantity = input.Accepted, RejectedQuantity = input.Rejected, EvidenceReference = input.EvidenceReference });
        }
        foreach (var input in command.Lines) foreach (var serial in input.Serials ?? [])
        {
            var poLine = order.Lines.Single(x => x.Id == input.PurchaseOrderLineId);
            db.ReceiptSerials.Add(new ReceiptSerial { ReceiptLineId = receipt.Lines.Single(x => x.PurchaseOrderLineId == poLine.Id).Id, LegalEntityId = order.LegalEntityId, SkuId = poLine.SkuId, Value = serial });
        }
        order.Version++;
        db.IdempotencyRecords.Add(new IdempotencyRecord { Scope = command.LegalEntityId, Key = key, PayloadHash = hash, ResponseJson = JsonSerializer.Serialize(new { receipt.Id, receipt.Status }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }) });
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, Actor = actor.UserId, Action = "ReceiptQcConfirmed", AggregateId = receipt.Id.ToString(), Detail = command.GrnId });
        order.Status = order.Lines.All(x => x.OpenQuantity == 0) ? OrderStatus.Open : OrderStatus.PartiallyReceived; db.Receipts.Add(receipt); db.InboxMessages.Add(new InboxMessage { ContractId = "H02", Scope = command.LegalEntityId, MessageKey = $"{command.GrnId}:{command.QcId}" }); await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { receipt.Id, receipt.Status });
    }
}
public sealed record QcCommand(string LegalEntityId, string GrnId, string QcId, Guid PurchaseOrderId, IReadOnlyList<QcLine> Lines);
public sealed record QcLine(Guid PurchaseOrderLineId, decimal Counted, decimal Accepted, decimal Rejected, string? EvidenceReference, IReadOnlyList<string>? Serials = null);
