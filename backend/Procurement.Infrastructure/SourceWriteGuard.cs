using Microsoft.EntityFrameworkCore;

namespace Procurement.Infrastructure;

public static class SourceWriteGuard
{
    public static async Task<bool> AllowAsync(ProcurementDbContext db, string legalEntityId, string warehouseId)
    {
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.LegalEntityId == legalEntityId && x.WarehouseId == warehouseId);
        if (authority?.Frozen == true) return false;
        // Serialize writes with cutover so an unchanged manifest cannot hide a concurrent command.
        if (authority is not null) authority.Version++;
        return true;
    }
}
