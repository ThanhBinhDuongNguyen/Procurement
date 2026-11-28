namespace Procurement.Domain;

public sealed class ReceiptDefectDisposition
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ReceiptLineId { get; init; }
    public decimal RejectedQuantity { get; init; }
    public required string ReasonCode { get; init; }
    public required string Disposition { get; init; }
    public required string EvidenceReference { get; init; }
    public required string RecordedBy { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
