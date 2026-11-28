using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/exceptions")]
public sealed class ExceptionsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        return Ok(await db.VisibleExceptions(actor).AsNoTracking().Where(x => x.LegalEntityId == legalEntityId).OrderBy(x => x.ReferenceId)
            .Select(x => new { x.Id, x.ReferenceId, x.ReasonCode, x.Owner, x.Status, x.DueAtUtc, x.Version, x.ClosureRequestedBy, x.VerifiedOutcomeReference }).ToListAsync());
    }
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var item = await db.VisibleExceptions(actor).AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        var activities = await db.ExceptionActivities.AsNoTracking().Where(x => x.ExceptionCaseId == id)
            .Select(x => new { x.Id, x.Actor, x.Action, x.Evidence, x.OutcomeReference }).ToListAsync();
        return Ok(new { item.Id, item.ReferenceId, item.ReasonCode, item.Owner, item.Status, item.DueAtUtc, item.Version, item.Evidence, item.ClosureRequestedBy, item.VerifiedOutcomeReference, activities });
    }
    [HttpPost]
    public async Task<IActionResult> Create(CreateException command)
    {
        actor.RequireLegalEntity(command.LegalEntityId);
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Ap, ProcurementRoles.Admin);
        if (new[] { command.ReferenceId, command.ReasonCode, command.Owner, command.Evidence }.Any(string.IsNullOrWhiteSpace)) return BadRequest(new { code = "EXCEPTION_FIELDS_REQUIRED" });
        if (!actor.Warehouses.Contains("*") && await db.OrderReferences(db.PurchaseOrders).ContainsAsync(command.ReferenceId.ToUpperInvariant()) && !await db.OrderReferences(db.VisibleOrders(actor)).ContainsAsync(command.ReferenceId.ToUpperInvariant())) return Forbid();
        if (command.DueAtUtc is not null && command.DueAtUtc <= DateTimeOffset.UtcNow) return BadRequest(new { code = "DUE_DATE_INVALID" });
        var item = new ExceptionCase { LegalEntityId = command.LegalEntityId, ReferenceId = command.ReferenceId, ReasonCode = command.ReasonCode, Owner = command.Owner, Evidence = command.Evidence, DueAtUtc = command.DueAtUtc };
        db.ExceptionCases.Add(item);
        db.ExceptionActivities.Add(new ExceptionActivity { ExceptionCaseId = item.Id, Actor = actor.UserId, Action = "Created", Evidence = command.Evidence });
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "ExceptionCreated", AggregateId = item.Id.ToString(), Detail = command.Evidence });
        await db.SaveChangesAsync(); return Created($"{Request.Path}/{item.Id}", new { item.Id, item.Status, item.Version });
    }
    [HttpPost("{id:guid}/assign")]
    public async Task<IActionResult> Assign(Guid id, AssignException command)
    {
        actor.RequireRole(ProcurementRoles.Admin);
        var scopes = actor.LegalEntities.ToArray();
        var item = await db.VisibleExceptions(actor).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        if (item.Version != command.ExpectedVersion || item.Status == ExceptionStatus.Closed) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Owner) || string.IsNullOrWhiteSpace(command.Evidence) || command.DueAtUtc <= DateTimeOffset.UtcNow) return BadRequest(new { code = "ASSIGNMENT_INVALID" });
        item.Owner = command.Owner; item.DueAtUtc = command.DueAtUtc; item.Version++;
        db.ExceptionActivities.Add(new ExceptionActivity { ExceptionCaseId = item.Id, Actor = actor.UserId, Action = "Assigned", Evidence = command.Evidence });
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "ExceptionAssigned", AggregateId = item.Id.ToString(), Detail = System.Text.Json.JsonSerializer.Serialize(command) });
        await db.SaveChangesAsync(); return Ok(new { item.Id, item.Version });
    }
    [HttpPost("{id:guid}/wait-external")] public async Task<IActionResult> WaitExternal(Guid id, Transition command) => await Change(id, command, ExceptionStatus.WaitingExternal, false);
    [HttpPost("{id:guid}/request-closure")] public async Task<IActionResult> RequestClosure(Guid id, Transition command) => await Change(id, command, ExceptionStatus.PendingClosure, true);
    [HttpPost("{id:guid}/approve-closure")] public async Task<IActionResult> ApproveClosure(Guid id, Transition command) { actor.RequireRole(ProcurementRoles.Approver, ProcurementRoles.Admin); return await Change(id, command, ExceptionStatus.Closed, true); }
    private async Task<IActionResult> Change(Guid id, Transition command, ExceptionStatus target, bool verified)
    {
        var scopes = actor.LegalEntities.ToArray();
        var item = await db.VisibleExceptions(actor).SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (item is null) return NotFound();
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Approver, ProcurementRoles.Admin, ProcurementRoles.Ap);
        if (item.Version != command.ExpectedVersion) return Problem(statusCode: 409, title: "VERSION_CONFLICT");
        var allowed = target switch
        {
            ExceptionStatus.WaitingExternal => item.Status == ExceptionStatus.Open,
            ExceptionStatus.PendingClosure => item.Status is ExceptionStatus.Open or ExceptionStatus.WaitingExternal,
            ExceptionStatus.Closed => item.Status == ExceptionStatus.PendingClosure,
            _ => false
        };
        if (!allowed) return Conflict(new { code = "STATE_CONFLICT" });
        if (verified && (!command.VerifiedOutcome || string.IsNullOrWhiteSpace(command.OutcomeReference))) return UnprocessableEntity(new { code = "WAITING_EVIDENCE" });
        if (string.IsNullOrWhiteSpace(command.Evidence)) return Problem(statusCode: 400, title: "VALIDATION_ERROR");
        if (target == ExceptionStatus.Closed && item.ClosureRequestedBy == actor.UserId) return Forbid();
        if (target == ExceptionStatus.PendingClosure) { item.ClosureRequestedBy = actor.UserId; item.VerifiedOutcomeReference = command.OutcomeReference; }
        if (target == ExceptionStatus.Closed && item.VerifiedOutcomeReference != command.OutcomeReference) return Conflict(new { code = "OUTCOME_CHANGED" });
        item.Status = target; item.Evidence = command.Evidence; item.Version++;
        db.ExceptionActivities.Add(new ExceptionActivity { ExceptionCaseId = item.Id, Actor = actor.UserId, Action = target.ToString(), Evidence = command.Evidence, OutcomeReference = command.OutcomeReference });
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "Exception" + target, AggregateId = item.Id.ToString(), Detail = command.Evidence });
        await db.SaveChangesAsync();
        return Ok(new { item.Id, item.Status, item.Version });
    }
}
public sealed record CreateException(string LegalEntityId, string ReferenceId, string ReasonCode, string Owner, string Evidence, DateTimeOffset? DueAtUtc = null);
public sealed record AssignException(int ExpectedVersion, string Owner, DateTimeOffset DueAtUtc, string Evidence);
public sealed record Transition(int ExpectedVersion, string Evidence, bool VerifiedOutcome, string? OutcomeReference = null);
