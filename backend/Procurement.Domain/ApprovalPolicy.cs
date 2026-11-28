namespace Procurement.Domain;

public sealed class ApprovalPolicy
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string CostCenter { get; init; }
    public required string Currency { get; init; }
    public int PolicyVersion { get; init; }
    public bool RequireDemandReference { get; init; }
    public required string BandsJson { get; init; }
    public required string CreatedBy { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
public sealed record ApprovalBand(long CeilingMinor, string RequiredRole);
