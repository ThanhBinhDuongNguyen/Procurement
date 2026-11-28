using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/policies/budgets")]
public sealed class BudgetPoliciesController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        var rows = await db.BudgetPolicies.Where(x => x.LegalEntityId == legalEntityId).AsNoTracking().ToListAsync();
        return Ok(rows.Select(x => new { x.Id, x.LegalEntityId, x.CostCenter, x.Currency, x.Period, limitMinor = x.LimitMinor.ToString(System.Globalization.CultureInfo.InvariantCulture), committedMinor = x.CommittedMinor.ToString(System.Globalization.CultureInfo.InvariantCulture), x.Version }));
    }
    [HttpPost]
    public async Task<IActionResult> Create(CreateBudgetPolicy command)
    {
        actor.RequireLegalEntity(command.LegalEntityId); actor.RequireRole(ProcurementRoles.Admin);
        if (command.LimitMinor < 0 || string.IsNullOrWhiteSpace(command.CostCenter) || command.Currency?.Length != 3 || !DateTime.TryParseExact(command.Period + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)) return BadRequest(new { code = "BUDGET_POLICY_INVALID" });
        var policy = new BudgetPolicy { LegalEntityId = command.LegalEntityId, CostCenter = command.CostCenter.Trim(), Currency = command.Currency.ToUpperInvariant(), Period = command.Period, LimitMinor = command.LimitMinor };
        db.BudgetPolicies.Add(policy);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = policy.LegalEntityId, Actor = actor.UserId, AggregateId = policy.Id.ToString(), Action = "BudgetPolicyCreated", Detail = System.Text.Json.JsonSerializer.Serialize(command) });
        await db.SaveChangesAsync(); return Created($"{Request.Path}/{policy.Id}", new { policy.Id, policy.Version });
    }
}
public sealed record CreateBudgetPolicy(string LegalEntityId, string CostCenter, string Currency, string Period, long LimitMinor);
