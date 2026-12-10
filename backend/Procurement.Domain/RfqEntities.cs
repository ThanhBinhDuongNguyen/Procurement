namespace Procurement.Domain;

public enum RfqStatus { Open, Awarded, Closed }

public sealed class RequestForQuotation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string Code { get; init; }
    public Guid PurchaseRequestId { get; init; }
    public required string WarehouseId { get; init; }
    public required string Currency { get; init; }
    public required string CreatedBy { get; init; }
    public DateTimeOffset DueAtUtc { get; init; }
    public RfqStatus Status { get; set; } = RfqStatus.Open;
    public Guid? AwardedQuoteId { get; set; }
    public Guid? PurchaseOrderId { get; set; }
    public string? AwardedBy { get; set; }
    public string? AwardReason { get; set; }
    public int Version { get; set; } = 1;
    public List<RequestForQuotationLine> Lines { get; } = [];
    public List<RfqQuote> Quotes { get; } = [];
}

public sealed class RequestForQuotationLine
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid RequestForQuotationId { get; init; }
    public Guid PurchaseRequestLineId { get; init; }
    public required string SkuId { get; init; }
    public required string Uom { get; init; }
    public decimal Quantity { get; init; }
    public long ApprovedUnitPriceMinor { get; init; }
}

public sealed class RfqQuote
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid RequestForQuotationId { get; init; }
    public Guid SupplierId { get; init; }
    public required string InvitedBy { get; init; }
    public DateTimeOffset InvitedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SubmittedAtUtc { get; set; }
    public string? RecordedBy { get; set; }
    public string? EvidenceReference { get; set; }
    public string? PaymentTerms { get; set; }
    public int? LeadTimeDays { get; set; }
    public DateTimeOffset? ValidUntilUtc { get; set; }
    public long LogisticsCostMinor { get; set; }
    public long OtherCostMinor { get; set; }
    public int Version { get; set; } = 1;
    public List<RfqQuoteLine> Lines { get; } = [];
}

public sealed class RfqQuoteEvidence
{
    public Guid QuoteId { get; set; }
    public string Extension { get; set; } = "";
    public byte[] Content { get; set; } = [];
}

public sealed class RfqQuoteLine
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid RfqQuoteId { get; init; }
    public Guid RequestForQuotationLineId { get; init; }
    public long UnitPriceMinor { get; init; }
}
