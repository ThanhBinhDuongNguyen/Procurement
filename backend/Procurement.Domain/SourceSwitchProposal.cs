namespace Procurement.Domain;

public sealed class SourceSwitchProposal
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SourceAuthorityId { get; init; }
    public int AuthorityVersion { get; init; }
    public required string ProposedBy { get; init; }
    public required string Checkpoint { get; init; }
    public required string MappingJson { get; init; }
    public required string ManifestJson { get; init; }
    public string Stage { get; set; } = "Frozen";
    public string? DrainEvidence { get; set; }
    public string? ReconciliationEvidence { get; set; }
    public string? ApprovedBy { get; set; }
    public int Version { get; set; } = 1;
}
