namespace Procurement.Domain;
public sealed class ImportEvidence
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ImportBatchId { get; init; }
    public int RowNumber { get; init; }
    public required string ExternalId { get; init; }
    public required string Kind { get; init; }
    public required string Raw { get; init; }
    public required string Hash { get; init; }
    public required string Status { get; set; }
    public string? ErrorCode { get; set; }
}
public sealed class CommittedImportSource
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string ExternalId { get; init; }
    public required string Kind { get; init; }
    public required string Hash { get; init; }
    public Guid ImportEvidenceId { get; init; }
}
