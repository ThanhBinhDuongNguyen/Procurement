namespace Procurement.Domain;

public sealed class FinancePayableEvidence
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string PayableId { get; init; }
    public Guid SupplierInvoiceId { get; init; }
    public required string Currency { get; init; }
    public long OriginalOpenMinor { get; init; }
    public long RemainingMinor { get; set; }
    public required string EvidenceReference { get; init; }
    public int SourceVersion { get; init; }
    public int Version { get; set; } = 1;
}
public sealed class VendorAdjustment
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string MemoId { get; init; }
    public required string Status { get; init; }
    public required string ApprovalReference { get; init; }
    public required string SourceCaseId { get; init; }
    public Guid PayableEvidenceId { get; init; }
    public long AmountMinor { get; init; }
    public required string PayloadJson { get; init; }
}
public sealed class CreditNoteReference
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string MemoId { get; init; }
    public Guid PayableEvidenceId { get; init; }
    public long AppliedMinor { get; init; }
}
