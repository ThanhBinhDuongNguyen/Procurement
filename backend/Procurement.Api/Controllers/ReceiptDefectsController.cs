using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/receipts/{id:guid}/defect-dispositions")]
public sealed class ReceiptDefectsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(Guid id)
    {
        if (!await db.Receipts.AnyAsync(x => x.Id == id && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId))) return NotFound();
        var lines = await db.ReceiptLines.AsNoTracking().Where(x => x.ReceiptId == id && x.RejectedQuantity > 0).ToListAsync();
        var ids = lines.Select(x => x.Id).ToArray(); var dispositions = await db.ReceiptDefectDispositions.AsNoTracking().Where(x => ids.Contains(x.ReceiptLineId)).ToListAsync();
        return Ok(lines.Select(line => { var evidence = dispositions.SingleOrDefault(x => x.ReceiptLineId == line.Id); return new { receiptLineId = line.Id, line.PurchaseOrderLineId, rejectedQuantity = line.RejectedQuantity.ToString("G29", CultureInfo.InvariantCulture), returnedRejectedQuantity = line.ReturnedRejectedQuantity.ToString("G29", CultureInfo.InvariantCulture), line.Superseded, status = line.ReturnedRejectedQuantity >= line.RejectedQuantity ? "Returned" : evidence is null ? "AwaitingDisposition" : evidence.Disposition == "ReturnToSupplier" ? "AwaitingReturn" : "Quarantined", evidence = evidence is null ? null : new { evidence.Id, evidence.ReasonCode, evidence.Disposition, evidence.EvidenceReference, evidence.RecordedBy, evidence.RecordedAtUtc } }; }));
    }

    [HttpPost]
    public async Task<IActionResult> Record(Guid id, DefectDispositionCommand command)
    {
        actor.RequireRole(ProcurementRoles.WarehouseQc);
        await using var tx = await CommandTransaction.BeginAsync(db);
        var receipt = await db.Receipts.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && db.VisibleOrders(actor).Any(o => o.Id == x.PurchaseOrderId));
        if (receipt is null) return NotFound();
        var order = await db.VisibleOrders(actor).SingleAsync(x => x.Id == receipt.PurchaseOrderId);
        if (receipt.Status != ReceiptStatus.QcConfirmed || order.Status is OrderStatus.Closed or OrderStatus.Cancelled || order.Version != command.ExpectedOrderVersion) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        var line = receipt.Lines.SingleOrDefault(x => x.Id == command.ReceiptLineId);
        if (line is null) return NotFound();
        if (line.RejectedQuantity <= 0 || line.Superseded || string.IsNullOrWhiteSpace(command.ReasonCode) || command.ReasonCode.Length > 64 || string.IsNullOrWhiteSpace(command.EvidenceReference) || command.Disposition is not ("Quarantine" or "ReturnToSupplier")) return BadRequest(new { code = "DEFECT_DISPOSITION_INVALID" });
        if (await db.ReceiptDefectDispositions.AnyAsync(x => x.ReceiptLineId == line.Id)) return Conflict(new { code = "DEFECT_DISPOSITION_ALREADY_RECORDED" });
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == order.LegalEntityId && x.WarehouseId == order.WarehouseId);
        if (authority?.Mode == "Connected") return Conflict(new { code = "LOCAL_WRITER_LOCKED" });
        if (!await SourceWriteGuard.AllowAsync(db, order.LegalEntityId, order.WarehouseId)) return Conflict(new { code = "SOURCE_FROZEN" });
        var value = new ReceiptDefectDisposition { ReceiptLineId = line.Id, RejectedQuantity = line.RejectedQuantity, ReasonCode = command.ReasonCode.Trim().ToUpperInvariant(), Disposition = command.Disposition, EvidenceReference = command.EvidenceReference, RecordedBy = actor.UserId };
        db.ReceiptDefectDispositions.Add(value); order.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = order.LegalEntityId, Actor = actor.UserId, Action = "ReceiptDefectDispositionRecorded", AggregateId = value.Id.ToString(), Detail = System.Text.Json.JsonSerializer.Serialize(new { command, stockEffect = "NONE", line.RejectedQuantity }) });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { value.Id, orderVersion = order.Version, stockEffect = "NONE" });
    }
}
public sealed record DefectDispositionCommand(int ExpectedOrderVersion, Guid ReceiptLineId, string ReasonCode, string Disposition, string EvidenceReference);
