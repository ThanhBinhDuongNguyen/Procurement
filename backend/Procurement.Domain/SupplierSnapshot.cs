namespace Procurement.Domain;

public sealed class SupplierSnapshot
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SupplierId { get; init; }
    public int SupplierVersion { get; init; }
    public required string Action { get; init; }
    public required string Actor { get; init; }
    public required string Reason { get; init; }
    public required string SnapshotJson { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
