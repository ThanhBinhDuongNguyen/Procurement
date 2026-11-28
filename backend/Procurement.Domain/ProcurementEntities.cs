namespace Procurement.Domain;

public enum SupplierStatus { Draft, Verified, Blocked }
public enum RequestStatus { Draft, Submitted, Approved, Rejected, Cancelled, PriceClarification }
public enum OrderStatus { Draft, Issued, Open, PartiallyReceived, Closed, Cancelled }
public enum ReceiptStatus { Recorded, QcConfirmed, Corrected }
public enum ExceptionStatus { Open, WaitingExternal, PendingClosure, Closed }

public sealed class Supplier
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string Code { get; init; }
    public required string Name { get; set; }
    public required string CountryCode { get; init; }
    public required string TaxIdentity { get; init; }
    public SupplierStatus Status { get; set; } = SupplierStatus.Draft;
    public string? PaymentAccountReference { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class PurchaseRequest
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string Code { get; init; }
    public required string CostCenter { get; set; }
    public required string Currency { get; set; }
    public required string CreatedBy { get; init; }
    public string? DemandReference { get; set; }
    public string? SplitReason { get; set; }
    public string? UnknownPriceReason { get; set; }
    public DateTimeOffset NeedByUtc { get; set; }
    public RequestStatus Status { get; set; } = RequestStatus.Draft;
    public int Version { get; set; } = 1;
    public List<PurchaseRequestLine> Lines { get; } = [];
}

public sealed class PurchaseRequestLine
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PurchaseRequestId { get; init; }
    public required string SkuId { get; init; }
    public required string Uom { get; init; }
    public decimal RequestedQuantity { get; init; }
    public long EstimatedUnitPriceMinor { get; init; }
}

public sealed class PurchaseOrder
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string Code { get; init; }
    public Guid SupplierId { get; set; }
    public required string WarehouseId { get; init; }
    public required string Currency { get; init; }
    public OrderStatus Status { get; set; } = OrderStatus.Draft;
    public int Version { get; set; } = 1;
    public int? IssuedVersion { get; set; }
    public string PaymentTerms { get; set; } = "DueOnReceipt";
    public bool AllowsAdvance { get; set; }
    public List<PurchaseOrderLine> Lines { get; } = [];
}

public sealed class BudgetPolicy
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string CostCenter { get; init; }
    public required string Currency { get; init; }
    public required string Period { get; init; }
    public long LimitMinor { get; set; }
    public long CommittedMinor { get; set; }
    public int Version { get; set; } = 1;
}
public sealed class BudgetCommitment { public Guid Id { get; init; } = Guid.NewGuid(); public Guid PurchaseRequestId { get; init; } public Guid BudgetPolicyId { get; init; } public long AmountMinor { get; init; } public long ReleasedMinor { get; set; } public bool Released { get; set; } }

public sealed class PurchaseOrderLine
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PurchaseOrderId { get; init; }
    public Guid? PurchaseRequestLineId { get; init; }
    public string? SourceLineCode { get; init; }
    public bool SerialRequired { get; init; }
    public required string SkuId { get; init; }
    public required string Uom { get; init; }
    public decimal OrderedQuantity { get; init; }
    public decimal CancelledQuantity { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal EffectiveOrderedQuantity => OrderedQuantity - CancelledQuantity;
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal OpenQuantity => EffectiveOrderedQuantity - NetAcceptedQuantity;
    public decimal ReturnedAcceptedQuantity { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal NetAcceptedQuantity => AcceptedQuantity - ReturnedAcceptedQuantity;
    public decimal AcceptedQuantity { get; set; }
    public decimal RejectedQuantity { get; set; }
    public long UnitPriceMinor { get; init; }
}

public sealed class Receipt
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string GrnId { get; init; }
    public required string QcId { get; init; }
    public Guid PurchaseOrderId { get; init; }
    public ReceiptStatus Status { get; set; } = ReceiptStatus.Recorded;
    public List<ReceiptLine> Lines { get; } = [];
}

public sealed class ReceiptLine
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ReceiptId { get; init; }
    public string? SourceGrnLineId { get; set; }
    public Guid PurchaseOrderLineId { get; init; }
    public decimal CountedQuantity { get; init; }
    public decimal AcceptedQuantity { get; init; }
    public decimal RejectedQuantity { get; init; }
    public decimal ReturnedAcceptedQuantity { get; set; }
    public decimal ReturnedRejectedQuantity { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal EligibleAcceptedQuantity => Superseded ? 0 : AcceptedQuantity - ReturnedAcceptedQuantity;
    public bool Superseded { get; set; }
    public string? EvidenceReference { get; init; }
}

public sealed class IdempotencyRecord { public Guid Id { get; init; } = Guid.NewGuid(); public required string Scope { get; init; } public required string Key { get; init; } public required string PayloadHash { get; init; } public required string ResponseJson { get; init; } public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow; }
public sealed class AuditEvent { public Guid Id { get; init; } = Guid.NewGuid(); public required string LegalEntityId { get; init; } public required string Actor { get; init; } public required string Action { get; init; } public required string AggregateId { get; init; } public required string Detail { get; init; } public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow; }
public sealed class OutboxMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string LegalEntityId { get; init; } = "";
    public required string ContractId { get; init; }
    public required string BusinessKey { get; init; }
    public required string PayloadJson { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? PublishedAtUtc { get; set; }
    public string DeliveryStatus { get; set; } = "Pending";
    public int Attempts { get; set; }
    public long NextAttemptTicks { get; set; }
    public long LeaseUntilTicks { get; set; }
    public string? LastErrorCode { get; set; }
    public string? AcknowledgementJson { get; set; }
    public int Version { get; set; } = 1;
}
public sealed class InboxMessage { public Guid Id { get; init; } = Guid.NewGuid(); public required string ContractId { get; init; } public required string Scope { get; init; } public required string MessageKey { get; init; } public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow; }
public sealed class ExceptionCase
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string ReferenceId { get; init; }
    public required string Owner { get; set; }
    public required string ReasonCode { get; init; }
    public ExceptionStatus Status { get; set; } = ExceptionStatus.Open;
    public string? Evidence { get; set; }
    public DateTimeOffset? DueAtUtc { get; set; }
    public string? ClosureRequestedBy { get; set; }
    public string? VerifiedOutcomeReference { get; set; }
    public int Version { get; set; } = 1;
}
public sealed class ExceptionActivity
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ExceptionCaseId { get; init; }
    public required string Actor { get; init; }
    public required string Action { get; init; }
    public required string Evidence { get; init; }
    public string? OutcomeReference { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
public sealed class SourceAuthority { public Guid Id { get; init; } = Guid.NewGuid(); public required string LegalEntityId { get; init; } public required string WarehouseId { get; init; } public required string Mode { get; set; } = "Standalone"; public required string Writer { get; set; } = "Procurement"; public required string Checkpoint { get; set; } public bool Frozen { get; set; } public int Version { get; set; } = 1; }
public sealed class ImportBatch { public Guid Id { get; init; } = Guid.NewGuid(); public required string LegalEntityId { get; init; } public required string Checksum { get; init; } public required string Status { get; set; } = "Previewed"; public string? OriginalSource { get; init; } public Guid? CorrectionOfBatchId { get; init; } public string? CorrectionReason { get; init; } public int Accepted { get; set; } public int Rejected { get; set; } public int Version { get; set; } = 1; public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow; }
