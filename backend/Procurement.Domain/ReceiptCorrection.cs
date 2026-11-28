namespace Procurement.Domain;

public sealed class ReceiptCorrection
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid OriginalReceiptId { get; init; }
    public Guid? ReplacementReceiptId { get; set; }
    public int OrderVersion { get; init; }
    public required string ProposedBy { get; init; }
    public required string Reason { get; init; }
    public required string EvidenceReference { get; init; }
    public required string ReplacementGrnId { get; init; }
    public required string ReplacementQcId { get; init; }
    public required string LinesJson { get; init; }
    public string Status { get; set; } = "PendingApproval";
    public string? ReviewedBy { get; set; }
    public DateTimeOffset? AppliedAtUtc { get; set; }
    public int Version { get; set; } = 1;
}
