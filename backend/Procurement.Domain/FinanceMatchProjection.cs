namespace Procurement.Domain;
public sealed class FinanceMatchProjection
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string MatchId { get; init; }
    public int MatchVersion { get; init; }
    public Guid SupplierInvoiceId { get; init; }
    public required string Status { get; init; }
    public required string PayloadJson { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
