using Microsoft.EntityFrameworkCore;

namespace Procurement.Infrastructure;

public static class AdvanceObligations
{
    public static async Task<decimal> UnappliedAsync(ProcurementDbContext db, Guid orderId)
    {
        var snapshots = await db.AdvanceProjections.AsNoTracking().Where(x => db.PurchaseAdvances.Any(a => a.Id == x.PurchaseAdvanceId && a.PurchaseOrderId == orderId)).ToListAsync();
        return snapshots.GroupBy(x => x.PurchaseAdvanceId).Select(x => x.MaxBy(v => v.SourceVersion)!).Sum(x => (decimal)x.PaidMinor - x.AppliedMinor);
    }
}
