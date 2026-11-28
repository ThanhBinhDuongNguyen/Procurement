namespace Procurement.Domain;

public sealed class SupplierInvoice
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public Guid SupplierId { get; init; }
    public Guid PurchaseOrderId { get; init; }
    public required string InvoiceNumber { get; init; }
    public required string Currency { get; init; }
    public required string EvidenceReference { get; init; }
    public int Version { get; set; } = 1;
    public List<SupplierInvoiceLine> Lines { get; } = [];
}
public sealed class SupplierInvoiceLine
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SupplierInvoiceId { get; init; }
    public Guid PurchaseOrderLineId { get; init; }
    public decimal Quantity { get; init; }
    public long UnitPriceMinor { get; init; }
}
public sealed class ReceiptInvoiceAllocation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ReceiptLineId { get; init; }
    public Guid SupplierInvoiceLineId { get; init; }
    public decimal Quantity { get; init; }
}
public sealed class MatchCase
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SupplierInvoiceId { get; init; }
    public required string Status { get; init; }
    public required string ReasonCode { get; init; }
    public required string CreatedBy { get; init; }
    public int InvoiceVersion { get; init; }
    public string EvidenceReference { get; init; } = "";
    public string SnapshotJson { get; init; } = "";
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
