using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api;

internal static class ConnectedPurchaseOrders
{
    public const string ContractId = "H01-CHANGE";
    public const string Waiting = "PendingWarehouse";
    public const string Applying = "PendingWarehouseCommit";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static bool Configured(IConfiguration? config, PurchaseOrder order) =>
        config?.GetValue<bool>("Outbox:Enabled") == true &&
        Endpoint(config) is not null && config["Outbox:ConnectedWarehouseId"] == order.WarehouseId &&
        (config.GetSection("Outbox:LegalEntities").Get<string[]>() ?? []).Contains(order.LegalEntityId);

    public static Uri? Endpoint(IConfiguration config) =>
        Uri.TryCreate(config["Outbox:H01ChangesEndpoint"], UriKind.Absolute, out var uri) &&
        (uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) && string.IsNullOrEmpty(uri.UserInfo) ? uri : null;

    public static Task<bool> IsConnectedAsync(ProcurementDbContext db, PurchaseOrder order) => db.SourceAuthorities.AnyAsync(x =>
        x.LegalEntityId == order.LegalEntityId && x.WarehouseId == order.WarehouseId && x.Mode == "Connected" && x.Writer == "WMS");

    public static Task<bool> HasHandoffAsync(ProcurementDbContext db, PurchaseOrder order) => db.OutboxMessages.AnyAsync(x =>
        x.ContractId == "H01" && x.LegalEntityId == order.LegalEntityId && x.BusinessKey.StartsWith(order.Id.ToString() + ":") &&
        x.DeliveryStatus == "Acknowledged");

    public static Task<bool> PendingAsync(ProcurementDbContext db, Guid orderId) => db.OutboxMessages.AnyAsync(x =>
        x.ContractId == ContractId && x.BusinessKey.StartsWith(orderId.ToString() + ":") &&
        (x.DeliveryStatus == "Preparing" || x.DeliveryStatus == "CommitPending" || x.DeliveryStatus == "AbortPending"));

    public static void Enqueue(ProcurementDbContext db, PurchaseOrder order, WarehousePurchaseChange command,
        ICurrentActor approver, int reviewVersion, string evidence)
    {
        var approval = new WarehousePurchaseApproval(command, reviewVersion, evidence,
            new WarehouseApprovalActor(approver.UserId, approver.Roles.ToHashSet(StringComparer.Ordinal),
                approver.LegalEntities.ToHashSet(StringComparer.Ordinal), approver.Warehouses.ToHashSet(StringComparer.Ordinal)));
        db.OutboxMessages.Add(new OutboxMessage
        {
            ContractId = ContractId, LegalEntityId = order.LegalEntityId, BusinessKey = $"{order.Id}:{command.Id}",
            PayloadJson = JsonSerializer.Serialize(approval, Json), DeliveryStatus = "Preparing"
        });
    }

    public static bool IsQuantity(decimal value) => value >= 0 && value <= int.MaxValue && value == decimal.Truncate(value);
}

internal sealed record WarehousePurchaseChange(Guid Id, string PoId, string LegalEntityId, string WarehouseId, string Kind,
    int ExpectedVersion, int NewVersion, string? VendorId, WarehousePurchaseLine[] Lines);
internal sealed record WarehousePurchaseLine(Guid LineId, int Quantity, int? ExpectedOpen, string? Sku, bool SerialRequired);
internal sealed record WarehousePurchaseApproval(WarehousePurchaseChange Change, int ReviewVersion, string Evidence, WarehouseApprovalActor Actor);
internal sealed record WarehouseApprovalActor(string UserId, HashSet<string> RoleSet, HashSet<string> EntitySet, HashSet<string> WarehouseSet) : ICurrentActor
{
    public IReadOnlySet<string> Roles => RoleSet;
    public IReadOnlySet<string> LegalEntities => EntitySet;
    public IReadOnlySet<string> Warehouses => WarehouseSet;
    public void RequireRole(params string[] roles)
    {
        if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException();
    }
    public void RequireLegalEntity(string legalEntityId)
    {
        if (!LegalEntities.Contains(legalEntityId)) throw new UnauthorizedAccessException();
    }
}
