namespace Procurement.Domain;

public sealed class PaymentAccountChangeProposal
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SupplierId { get; init; }
    public int SupplierVersion { get; init; }
    public required string ProposedBy { get; init; }
    public required string AccountReference { get; init; }
    public required string EvidenceReference { get; init; }
    public string? ApprovedBy { get; set; }
    public string? VerificationReference { get; set; }
    public DateTimeOffset ProposedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public int Version { get; set; } = 1;
}
