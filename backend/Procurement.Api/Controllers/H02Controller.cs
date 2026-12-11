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

[ApiController, Route("internal/contracts/H02/events")]
[Authorize(AuthenticationSchemes = IntegrationAuthenticationHandler.SchemeName, Roles = "Integration")]
public sealed class H02Controller(ProcurementDbContext db, ICurrentActor actor, ContractSchemas schemas) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive(JsonElement payload)
    {
        if (!schemas.Valid("H02", "request", JsonNode.Parse(payload.GetRawText()))) return BadRequest(new { code = "VALIDATION_ERROR" });
        var scope = payload.GetProperty("legalEntityId").GetString()!;
        var data = payload.GetProperty("data");
        if (payload.GetProperty("source").GetString() != "WMS" || User.FindFirst("source")?.Value != "WMS" || payload.GetProperty("target").GetString() != "PROC" || !actor.LegalEntities.Contains(scope) || !User.FindAll("warehouse").Any(x => x.Value == data.GetProperty("warehouseId").GetString())) return Forbid();
        await using var tx = await db.Database.BeginTransactionAsync();
        var recordScope = "H02:" + scope + ":WMS";
        var key = payload.GetProperty("idempotencyKey").GetString()!;
        var hash = IdempotencyFilter.Hash(payload);
        var existing = await db.IdempotencyRecords.SingleOrDefaultAsync(x => x.Scope == recordScope && x.Key == key);
        if (existing is not null) return existing.PayloadHash == hash ? Content(existing.ResponseJson, "application/json") : Conflict(new { code = "IDEMPOTENCY_CONFLICT" });
        var poCode = data.GetProperty("poId").GetString();
        var order = await db.PurchaseOrders.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Code == poCode && x.LegalEntityId == scope);
        if (order is null) return NotFound();
        if (order.WarehouseId != data.GetProperty("warehouseId").GetString() || order.IssuedVersion != data.GetProperty("poVersion").GetInt32()) return Conflict(new { code = "VERSION_OR_WAREHOUSE_CONFLICT" });
        if (await ConnectedPurchaseOrders.PendingAsync(db, order.Id)) return Conflict(new { code = "WMS_PO_CHANGE_PENDING" });
        var lines = new List<QcLine>();
        var serials = new Dictionary<Guid, string[]>();
        foreach (var input in data.GetProperty("lines").EnumerateArray())
        {
            if (!Guid.TryParse(input.GetProperty("poLineId").GetString(), out var lineId)) return BadRequest(new { code = "PO_LINE_INVALID" });
            var line = order.Lines.SingleOrDefault(x => x.Id == lineId);
            if (line is null || line.SkuId != input.GetProperty("skuId").GetString() || line.Uom != input.GetProperty("uom").GetString()) return BadRequest(new { code = "SKU_UOM_MISMATCH" });
            if (!decimal.TryParse(input.GetProperty("countedQty").GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var counted) || !decimal.TryParse(input.GetProperty("acceptedQty").GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var accepted) || !decimal.TryParse(input.GetProperty("rejectedQty").GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rejected)) return BadRequest(new { code = "QUANTITY_INVALID" });
            var values = input.GetProperty("serials").EnumerateArray().Select(x => x.GetString()!).ToArray();
            if (!serials.TryAdd(lineId, values)) return BadRequest(new { code = "DUPLICATE_LINE" });
            lines.Add(new QcLine(lineId, counted, accepted, rejected, input.TryGetProperty("evidenceRef", out var evidence) ? evidence.GetString() : null, values));
        }
        var grn = data.GetProperty("grnId").GetString()!; var qc = data.GetProperty("qcId").GetString()!;
        // An existing GRN/QC must replay its exact source contract envelope.
        if (await db.Receipts.AnyAsync(x => x.LegalEntityId == scope && x.GrnId == grn && x.QcId == qc)) return Conflict(new { code = "GRN_QC_ALREADY_RECORDED" });
        var result = await new ReceiptsController(db, actor).Confirm(new QcCommand(scope, grn, qc, order.Id, lines));
        if (result is not OkObjectResult) return result;
        var receipt = await db.Receipts.Include(x => x.Lines).SingleAsync(x => x.LegalEntityId == scope && x.GrnId == grn && x.QcId == qc);
        foreach (var line in receipt.Lines) line.SourceGrnLineId = data.GetProperty("lines").EnumerateArray().Single(x => x.GetProperty("poLineId").GetString() == line.PurchaseOrderLineId.ToString()).GetProperty("grnLineId").GetString();
        var ack = new { messageId = payload.GetProperty("messageId").GetString(), contractId = "H02", schemaVersion = 2, correlationId = payload.GetProperty("correlationId").GetString(), processedAt = DateTime.UtcNow.ToString("O"), outcome = "ACCEPTED", data = new { receiptRef = receipt.Id.ToString() } };
        var raw = JsonSerializer.Serialize(ack);
        if (!schemas.Valid("H02", "response", JsonNode.Parse(raw))) throw new InvalidOperationException("Generated H02 ACK failed schema validation.");
        db.IdempotencyRecords.Add(new IdempotencyRecord { Scope = recordScope, Key = key, PayloadHash = hash, ResponseJson = raw });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Content(raw, "application/json");
    }
}
