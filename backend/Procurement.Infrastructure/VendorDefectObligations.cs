using Microsoft.EntityFrameworkCore;
using Procurement.Domain;

namespace Procurement.Infrastructure;

public static class VendorDefectObligations
{
    public static async Task<Guid?> LineIdAsync(ProcurementDbContext db, VendorDefectCase item) => item.PurchaseOrderLineId ?? await db.VendorDefectMappings.Where(x => x.VendorDefectCaseId == item.Id).Select(x => (Guid?)x.PurchaseOrderLineId).SingleOrDefaultAsync();

    public static async Task<bool> HasOpenAsync(ProcurementDbContext db, Guid[] lineIds)
    {
        var cases = await db.VendorDefectCases.Where(x => x.Status == "OpenVendorClaim" && x.PurchaseOrderLineId != null && lineIds.Contains(x.PurchaseOrderLineId.Value) || db.VendorDefectMappings.Any(m => m.VendorDefectCaseId == x.Id && lineIds.Contains(m.PurchaseOrderLineId))).ToListAsync();
        foreach (var item in cases)
        {
            var lineId = await LineIdAsync(db, item);
            var price = await db.PurchaseOrderLines.Where(x => x.Id == lineId).Select(x => x.UnitPriceMinor).SingleAsync();
            var amount = item.Quantity * price;
            var reference = item.Id.ToString();
            if (await db.ExceptionCases.AnyAsync(x => x.LegalEntityId == item.LegalEntityId && x.ReferenceId == reference && x.Status != ExceptionStatus.Closed)) return true;
            var applied = (await db.VendorAdjustments.Where(x => x.LegalEntityId == item.LegalEntityId && x.SourceCaseId == reference && x.Status == "APPLIED").Select(x => x.AmountMinor).ToListAsync()).Sum(x => (decimal)x);
            if (amount <= 0 || applied < amount) return true;
        }
        return false;
    }
}
