namespace Procurement.Domain;

public sealed class LocalMatchApproval
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SupplierInvoiceId { get; init; }
    public Guid MatchCaseId { get; init; }
    public int InvoiceVersion { get; init; }
    public required string ApprovedBy { get; init; }
    public required string EvidenceReference { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
