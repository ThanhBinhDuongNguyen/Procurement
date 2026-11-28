namespace Procurement.Domain;

public sealed class PurchaseAdvance
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PurchaseOrderId { get; init; }
    public long AmountMinor { get; init; }
    public required string Currency { get; init; }
    public required string ProposedBy { get; init; }
    public required string Reason { get; init; }
    public required string EvidenceReference { get; init; }
    public string Status { get; set; } = "PendingApproval";
    public string? ReviewedBy { get; set; }
    public int Version { get; set; } = 1;
}
public sealed class AdvanceProjection
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PurchaseAdvanceId { get; init; }
    public int SourceVersion { get; init; }
    public long PaidMinor { get; init; }
    public long AppliedMinor { get; init; }
    public required string EvidenceReference { get; init; }
    public required string PayloadHash { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
