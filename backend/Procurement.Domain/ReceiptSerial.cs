namespace Procurement.Domain;
public sealed class ReceiptSerial
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ReceiptLineId { get; init; }
    public required string LegalEntityId { get; init; }
    public required string SkuId { get; init; }
    public required string Value { get; init; }
    public bool IsActive { get; set; } = true;
}

public sealed class SerialDeactivation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ReceiptSerialId { get; init; }
    public Guid? SupplierReturnId { get; init; }
    public Guid? ReceiptCorrectionId { get; init; }
    public required string EvidenceReference { get; init; }
    public required string RecordedBy { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
