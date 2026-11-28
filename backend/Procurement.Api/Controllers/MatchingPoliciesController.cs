using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/policies/matching-tolerance")]
public sealed class MatchingPoliciesController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        return Ok(await db.MatchingTolerancePolicies.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId).OrderBy(x => x.Currency).ThenByDescending(x => x.PolicyVersion).Select(x => new { x.Id, x.Currency, x.PolicyVersion, x.UnitPriceBasisPoints, x.InvoiceVarianceMinor, x.ApprovedBy, x.EvidenceReference, x.RecordedAtUtc }).ToListAsync());
    }
    [HttpPost]
    public async Task<IActionResult> Approve(ToleranceCommand command)
    {
        actor.RequireRole(ProcurementRoles.Approver); actor.RequireLegalEntity(command.LegalEntityId);
        if (command.Currency?.Length != 3 || command.Currency.Any(x => x is < 'A' or > 'Z') || command.UnitPriceBasisPoints is < 0 or > 10000 || command.InvoiceVarianceMinor < 0 || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "TOLERANCE_POLICY_INVALID" });
        await using var tx = await CommandTransaction.BeginAsync(db);
        var version = await db.MatchingTolerancePolicies.Where(x => x.LegalEntityId == command.LegalEntityId && x.Currency == command.Currency).Select(x => (int?)x.PolicyVersion).MaxAsync() ?? 0;
        if (version != command.ExpectedPolicyVersion) return Conflict(new { code = "POLICY_VERSION_CONFLICT" });
        var policy = new MatchingTolerancePolicy { LegalEntityId = command.LegalEntityId, Currency = command.Currency, PolicyVersion = version + 1, UnitPriceBasisPoints = command.UnitPriceBasisPoints, InvoiceVarianceMinor = command.InvoiceVarianceMinor, ApprovedBy = actor.UserId, EvidenceReference = command.EvidenceReference };
        db.MatchingTolerancePolicies.Add(policy);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = command.LegalEntityId, Actor = actor.UserId, Action = "MatchingToleranceApproved", AggregateId = policy.Id.ToString(), Detail = System.Text.Json.JsonSerializer.Serialize(command) });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { policy.Id, policy.PolicyVersion });
    }
}
public sealed record ToleranceCommand(string LegalEntityId, string Currency, int ExpectedPolicyVersion, int UnitPriceBasisPoints, long InvoiceVarianceMinor, string EvidenceReference);
