using Microsoft.EntityFrameworkCore;
using Procurement.Domain;

namespace Procurement.Infrastructure;

public static class ReceiptSerialEvidence
{
    public static async Task<string?> ValidateAsync(ProcurementDbContext db, string entity, IReadOnlyList<(PurchaseOrderLine Line, decimal Accepted, IReadOnlyList<string> Values)> inputs, Guid[]? replacingLineIds = null)
    {
        var seen = new HashSet<(string Sku, string Value)>();
        foreach (var input in inputs)
        {
            if (input.Values.Any(string.IsNullOrWhiteSpace) || (input.Line.SerialRequired || input.Values.Count > 0) && (input.Accepted != decimal.Truncate(input.Accepted) || input.Values.Count != input.Accepted)) return "SERIAL_EVIDENCE_REQUIRED_OR_DUPLICATE";
            foreach (var value in input.Values) if (!seen.Add((input.Line.SkuId, value))) return "SERIAL_EVIDENCE_REQUIRED_OR_DUPLICATE";
            var values = input.Values.ToArray(); var excluded = replacingLineIds ?? [];
            if (await db.ReceiptSerials.AnyAsync(x => x.IsActive && x.LegalEntityId == entity && x.SkuId == input.Line.SkuId && values.Contains(x.Value) && !excluded.Contains(x.ReceiptLineId))) return "SERIAL_ALREADY_RECEIVED";
        }
        return null;
    }

    public static void Deactivate(ProcurementDbContext db, IEnumerable<ReceiptSerial> serials, Guid? returnId, Guid? correctionId, string actor, string evidence)
    {
        foreach (var serial in serials)
        {
            serial.IsActive = false;
            db.SerialDeactivations.Add(new SerialDeactivation { ReceiptSerialId = serial.Id, SupplierReturnId = returnId, ReceiptCorrectionId = correctionId, RecordedBy = actor, EvidenceReference = evidence });
        }
    }

    public static async Task<Guid[]> CorrectionHistoryLineIdsAsync(ProcurementDbContext db, Receipt receipt)
    {
        var receiptIds = new HashSet<Guid> { receipt.Id }; var cursor = receipt.Id;
        while (true)
        {
            var parent = await db.ReceiptCorrections.Where(x => x.ReplacementReceiptId == cursor && x.Status == "Applied").Select(x => (Guid?)x.OriginalReceiptId).SingleOrDefaultAsync();
            if (parent is null || !receiptIds.Add(parent.Value)) break;
            cursor = parent.Value;
        }
        return await db.ReceiptLines.Where(x => receiptIds.Contains(x.ReceiptId)).Select(x => x.Id).ToArrayAsync();
    }
}
