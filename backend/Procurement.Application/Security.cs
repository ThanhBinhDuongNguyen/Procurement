namespace Procurement.Application;

public interface ICurrentActor
{
    string UserId { get; }
    IReadOnlySet<string> Roles { get; }
    IReadOnlySet<string> LegalEntities { get; }
    IReadOnlySet<string> Warehouses { get; }
    void RequireRole(params string[] roles);
    void RequireLegalEntity(string legalEntityId);
}

public static class WarehousePermissions
{
    public static bool CanAccessWarehouse(this ICurrentActor actor, string warehouseId) => actor.Warehouses.Contains("*") || actor.Warehouses.Contains(warehouseId);
    public static void RequireWarehouse(this ICurrentActor actor, string warehouseId)
    {
        if (!actor.CanAccessWarehouse(warehouseId)) throw new UnauthorizedAccessException("Không có quyền truy cập kho này.");
    }
}

public static class ProcurementRoles { public const string Requester = "Requester"; public const string Buyer = "Buyer"; public const string Approver = "Approver"; public const string WarehouseQc = "WarehouseQc"; public const string Ap = "Ap"; public const string Admin = "Admin"; }
