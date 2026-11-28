using Procurement.Application;
using Procurement.Domain;

namespace Procurement.Infrastructure;

public static class WarehouseAccess
{
    // Apply to user-visible resources only. PR/budget aggregate caps deliberately use all orders.
    public static IQueryable<PurchaseOrder> VisibleOrders(this ProcurementDbContext db, ICurrentActor actor)
    {
        var entities = actor.LegalEntities.ToArray(); var warehouses = actor.Warehouses.ToArray(); var all = warehouses.Contains("*");
        return db.PurchaseOrders.Where(x => entities.Contains(x.LegalEntityId) && (all || warehouses.Contains(x.WarehouseId)));
    }

    public static IQueryable<string> OrderReferences(this ProcurementDbContext db, IQueryable<PurchaseOrder> orders)
    {
        var ids = orders.Select(x => x.Id); var lines = db.PurchaseOrderLines.Where(x => ids.Contains(x.PurchaseOrderId)).Select(x => x.Id);
        var receipts = db.Receipts.Where(x => ids.Contains(x.PurchaseOrderId)).Select(x => x.Id);
        return orders.Select(x => x.Id.ToString()).Union(orders.Select(x => x.Code))
            .Union(lines.Select(x => x.ToString())).Union(receipts.Select(x => x.ToString()))
            .Union(db.ReceiptLines.Where(x => receipts.Contains(x.ReceiptId)).Select(x => x.Id.ToString()))
            .Union(db.SupplierInvoices.Where(x => ids.Contains(x.PurchaseOrderId)).Select(x => x.Id.ToString()))
            .Union(db.SupplierReturns.Where(x => db.ReceiptLines.Any(r => r.Id == x.ReceiptLineId && receipts.Contains(r.ReceiptId))).Select(x => x.Id.ToString()))
            .Union(db.OrderCancellations.Where(x => ids.Contains(x.PurchaseOrderId)).Select(x => x.Id.ToString()))
            .Union(db.OrderAmendments.Where(x => ids.Contains(x.PurchaseOrderId)).Select(x => x.Id.ToString()))
            .Union(db.PurchaseAdvances.Where(x => ids.Contains(x.PurchaseOrderId)).Select(x => x.Id.ToString()))
            .Union(db.ReceiptCorrections.Where(x => receipts.Contains(x.OriginalReceiptId)).Select(x => x.Id.ToString()))
            .Union(db.VendorDefectCases.Where(x => x.PurchaseOrderLineId != null && lines.Contains(x.PurchaseOrderLineId.Value) || db.VendorDefectMappings.Any(m => m.VendorDefectCaseId == x.Id && lines.Contains(m.PurchaseOrderLineId))).Select(x => x.Id.ToString()))
            .Union(db.ReplacementClaims.Where(x => lines.Contains(x.PurchaseOrderLineId)).Select(x => x.Id.ToString())).Select(x => x.ToUpper());
    }

    public static IQueryable<ExceptionCase> VisibleExceptions(this ProcurementDbContext db, ICurrentActor actor)
    {
        var entities = actor.LegalEntities.ToArray(); var all = actor.Warehouses.Contains("*"); var user = actor.UserId;
        var allowed = db.OrderReferences(db.VisibleOrders(actor));
        var protectedReferences = db.OrderReferences(db.PurchaseOrders);
        return db.ExceptionCases.Where(x => entities.Contains(x.LegalEntityId) && (all || allowed.Contains(x.ReferenceId.ToUpper()) || !protectedReferences.Contains(x.ReferenceId.ToUpper()) && x.Owner == user));
    }
}
