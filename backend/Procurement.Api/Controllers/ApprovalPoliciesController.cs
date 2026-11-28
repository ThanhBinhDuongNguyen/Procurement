using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/policies/approvals")]
public sealed class ApprovalPoliciesController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        var rows = await db.ApprovalPolicies.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId).OrderByDescending(x => x.PolicyVersion).ToListAsync();
        return Ok(rows.Select(x => new { x.Id, x.CostCenter, x.Currency, x.PolicyVersion, x.RequireDemandReference, bands = JsonSerializer.Deserialize<ApprovalBand[]>(x.BandsJson) }));
    }
    [HttpPost]
    public async Task<IActionResult> Create(ApprovalPolicyCommand command)
    {
        actor.RequireRole(ProcurementRoles.Admin); actor.RequireLegalEntity(command.LegalEntityId);
        if (string.IsNullOrWhiteSpace(command.CostCenter) || command.Currency?.Length != 3 || command.Bands.Count == 0 || command.Bands.Count > 20 || command.Bands.Any(x => x.CeilingMinor <= 0 || string.IsNullOrWhiteSpace(x.RequiredRole) || !System.Text.RegularExpressions.Regex.IsMatch(x.RequiredRole, "^[A-Za-z][A-Za-z0-9._-]{0,63}$")) || !command.Bands.Select(x => x.CeilingMinor).SequenceEqual(command.Bands.Select(x => x.CeilingMinor).Distinct().Order())) return BadRequest(new { code = "APPROVAL_BANDS_INVALID" });
        await using var tx = await CommandTransaction.BeginAsync(db);
        var currency = command.Currency.ToUpperInvariant(); var center = command.CostCenter.Trim();
        var latest = await db.ApprovalPolicies.Where(x => x.LegalEntityId == command.LegalEntityId && x.CostCenter == center && x.Currency == currency).MaxAsync(x => (int?)x.PolicyVersion) ?? 0;
        if (latest != command.ExpectedPolicyVersion) return Conflict(new { code = "POLICY_VERSION_CONFLICT" });
        var policy = new ApprovalPolicy { LegalEntityId = command.LegalEntityId, CostCenter = center, Currency = currency, PolicyVersion = latest + 1, RequireDemandReference = command.RequireDemandReference, BandsJson = JsonSerializer.Serialize(command.Bands), CreatedBy = actor.UserId };
        db.ApprovalPolicies.Add(policy);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = policy.LegalEntityId, Actor = actor.UserId, AggregateId = policy.Id.ToString(), Action = "ApprovalPolicyVersionCreated", Detail = policy.BandsJson });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { policy.Id, policy.PolicyVersion });
    }
}
public sealed record ApprovalPolicyCommand(string LegalEntityId, string CostCenter, string Currency, int ExpectedPolicyVersion, bool RequireDemandReference, IReadOnlyList<ApprovalBand> Bands);
