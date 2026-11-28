namespace Procurement.Domain;

public sealed class OrderCancellation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PurchaseOrderId { get; init; }
    public int OrderVersion { get; init; }
    public required string ProposedBy { get; init; }
    public required string Reason { get; init; }
    public required string EvidenceReference { get; init; }
    public required string LinesJson { get; init; }
    public string Status { get; set; } = "PendingApproval";
    public string? ApprovedBy { get; set; }
    public int Version { get; set; } = 1;
}
public sealed record CancelOpenLine(Guid PurchaseOrderLineId, decimal Quantity);
