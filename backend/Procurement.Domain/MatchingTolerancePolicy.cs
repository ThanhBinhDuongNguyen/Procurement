namespace Procurement.Domain;

public sealed class MatchingTolerancePolicy
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string Currency { get; init; }
    public int PolicyVersion { get; init; }
    public int UnitPriceBasisPoints { get; init; }
    public long InvoiceVarianceMinor { get; init; }
    public required string ApprovedBy { get; init; }
    public required string EvidenceReference { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
