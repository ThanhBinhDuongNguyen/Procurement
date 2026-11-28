namespace Procurement.Domain;

public sealed class VendorDefectCase
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string RmaId { get; init; }
    public required string QcId { get; init; }
    public Guid? PurchaseOrderLineId { get; init; }
    public decimal Quantity { get; init; }
    public required string Status { get; init; }
    public required string EvidenceReference { get; init; }
    public required string PayloadJson { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

// Mapping is additional source evidence; the received H09 event remains immutable.
public sealed class VendorDefectMapping
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid VendorDefectCaseId { get; init; }
    public Guid PurchaseOrderLineId { get; init; }
    public required string MappedBy { get; init; }
    public required string EvidenceReference { get; init; }
    public required string PayloadHash { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
