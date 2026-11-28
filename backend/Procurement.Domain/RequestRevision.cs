namespace Procurement.Domain;
public sealed class RequestRevision
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PurchaseRequestId { get; init; }
    public int RequestVersion { get; init; }
    public required string SubmittedBy { get; init; }
    public required string SnapshotJson { get; init; }
    public Guid? ApprovalPolicyId { get; init; }
    public int ApprovalPolicyVersion { get; init; }
    public string RequiredApprovalRole { get; init; } = "Approver";
    public long DemandAmountMinor { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class PriceExceptionAcceptance
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PurchaseRequestId { get; init; }
    public Guid RequestRevisionId { get; init; }
    public required string AcceptedBy { get; init; }
    public required string Reason { get; init; }
    public required string EvidenceReference { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
