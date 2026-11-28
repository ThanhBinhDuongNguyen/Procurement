namespace Procurement.Domain;

public sealed class ReplacementClaim
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public Guid PurchaseOrderLineId { get; init; }
    public required string ReasonCode { get; init; }
    public required string EvidenceReference { get; init; }
    public required string CreatedBy { get; init; }
    public DateTimeOffset? SupplierEtaUtc { get; set; }
    public string Status { get; set; } = "Open";
    public int Version { get; set; } = 1;
}
public sealed class SupplierReturn
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public Guid ReceiptLineId { get; init; }
    public decimal Quantity { get; init; }
    public required string ReasonCode { get; init; }
    public required string EvidenceReference { get; init; }
    public required string CreatedBy { get; init; }
    public string Status { get; set; } = "Proposed";
    public decimal ReturnedAcceptedQuantity { get; set; }
    public decimal ReturnedRejectedQuantity { get; set; }
    public string? PhysicalEvidenceReference { get; set; }
    public string? CompletedBy { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public int Version { get; set; } = 1;
}
