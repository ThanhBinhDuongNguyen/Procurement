using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/suppliers")]
public sealed class SuppliersController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet("{id:guid}/payment-account-proposals")]
    public async Task<IActionResult> AccountProposals(Guid id)
    {
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Approver, ProcurementRoles.Admin);
        var scopes = actor.LegalEntities.ToArray();
        if (!await db.Suppliers.AnyAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId))) return NotFound();
        return Ok(await db.PaymentAccountChangeProposals.AsNoTracking().Where(x => x.SupplierId == id).Select(x => new { x.Id, x.SupplierId, x.SupplierVersion, x.ProposedBy, x.EvidenceReference, x.ApprovedBy, x.VerificationReference, x.Version }).ToListAsync());
    }
    [HttpGet] public async Task<IActionResult> List([FromQuery] string legalEntityId) { actor.RequireLegalEntity(legalEntityId); return Ok(await db.Suppliers.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId).OrderBy(x => x.Code).Select(x => new SupplierDto(x.Id, x.Code, x.Name, x.Status, x.Version)).ToListAsync()); }
    [HttpPost] public async Task<IActionResult> Create(CreateSupplier command)
    {
        actor.RequireLegalEntity(command.LegalEntityId); actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Admin);
        if (string.IsNullOrWhiteSpace(command.Code) || string.IsNullOrWhiteSpace(command.Name) || string.IsNullOrWhiteSpace(command.TaxIdentity)) return Problem(statusCode: 400, title: "VALIDATION_ERROR", detail: "Thiếu mã, tên hoặc mã số thuế.");
        await using var transaction = await CommandTransaction.BeginAsync(db);
        var country = command.CountryCode.Trim().ToUpperInvariant(); var tax = SupplierIdentity.NormalizeTax(command.TaxIdentity);
        if (country.Length != 2 || country.Any(x => x is < 'A' or > 'Z') || tax.Length == 0) return BadRequest(new { code = "SUPPLIER_IDENTITY_INVALID" });
        var identities = await db.Suppliers.AsNoTracking().Where(x => x.LegalEntityId == command.LegalEntityId && x.CountryCode == country).Select(x => x.TaxIdentity).ToListAsync();
        if (identities.Any(x => SupplierIdentity.NormalizeTax(x) == tax)) return Conflict(new { code = "SUPPLIER_TAX_IDENTITY_DUPLICATE" });
        var item = new Supplier { LegalEntityId = command.LegalEntityId, Code = command.Code.Trim().ToUpperInvariant(), Name = command.Name.Trim(), CountryCode = country, TaxIdentity = tax }; db.Suppliers.Add(item); Snapshot(item, "Created", "Original tax identity: " + command.TaxIdentity); db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "SupplierCreated", AggregateId = item.Id.ToString(), Detail = item.Code }); await db.SaveChangesAsync(); await transaction.CommitAsync(); return CreatedAtAction(nameof(Get), new { id = item.Id }, new SupplierDto(item.Id, item.Code, item.Name, item.Status, item.Version));
    }
    [HttpGet("{id:guid}")] public async Task<IActionResult> Get(Guid id) { var item = await db.Suppliers.FindAsync(id); if (item is null) return NotFound(); actor.RequireLegalEntity(item.LegalEntityId); return Ok(new SupplierDto(item.Id, item.Code, item.Name, item.Status, item.Version)); }
    [HttpPost("{id:guid}/verify")] public async Task<IActionResult> Verify(Guid id, VersionCommand command) { var item = await db.Suppliers.FindAsync(id); if (item is null) return NotFound(); actor.RequireLegalEntity(item.LegalEntityId); actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Admin); if (item.Version != command.ExpectedVersion || item.Status != SupplierStatus.Draft) return Problem(statusCode: 409, title: "VERSION_OR_STATE_CONFLICT"); item.Status = SupplierStatus.Verified; item.Version++; Snapshot(item, "Verified", item.Code); db.AuditEvents.Add(new AuditEvent { LegalEntityId = item.LegalEntityId, Actor = actor.UserId, Action = "SupplierVerified", AggregateId = item.Id.ToString(), Detail = item.Code }); await db.SaveChangesAsync(); return Ok(new SupplierDto(item.Id, item.Code, item.Name, item.Status, item.Version)); }
    [HttpPost("{id:guid}/block")]
    public async Task<IActionResult> Block(Guid id, BlockSupplierCommand command)
    {
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Admin);
        var scopes = actor.LegalEntities.ToArray();
        var supplier = await db.Suppliers.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (supplier is null) return NotFound();
        if (supplier.Version != command.ExpectedVersion || supplier.Status == SupplierStatus.Blocked) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Reason)) return BadRequest(new { code = "REASON_REQUIRED" });
        supplier.Status = SupplierStatus.Blocked; supplier.Version++; Snapshot(supplier, "Blocked", command.Reason);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = supplier.LegalEntityId, Actor = actor.UserId, Action = "SupplierBlocked", AggregateId = id.ToString(), Detail = command.Reason });
        var orders = await db.PurchaseOrders.Where(x => x.SupplierId == id && x.Status != OrderStatus.Closed && x.Status != OrderStatus.Cancelled).ToListAsync();
        foreach (var order in orders)
        {
            var reference = order.Id.ToString();
            if (!await db.ExceptionCases.AnyAsync(x => x.LegalEntityId == supplier.LegalEntityId && x.ReferenceId == reference && x.ReasonCode == "SUPPLIER_BLOCKED"))
                db.ExceptionCases.Add(new ExceptionCase { LegalEntityId = supplier.LegalEntityId, ReferenceId = reference, ReasonCode = "SUPPLIER_BLOCKED", Owner = actor.UserId, Evidence = command.Reason });
        }
        await db.SaveChangesAsync();
        return Ok(new SupplierDto(supplier.Id, supplier.Code, supplier.Name, supplier.Status, supplier.Version));
    }

    [HttpPost("{id:guid}/payment-account-proposals")]
    public async Task<IActionResult> ProposeAccount(Guid id, AccountProposalCommand command)
    {
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Admin);
        var scopes = actor.LegalEntities.ToArray();
        var supplier = await db.Suppliers.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (supplier is null) return NotFound();
        if (supplier.Version != command.ExpectedVersion || supplier.Status != SupplierStatus.Verified) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.AccountReference) || string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "EVIDENCE_REQUIRED" });
        var proposal = new PaymentAccountChangeProposal { SupplierId = id, SupplierVersion = supplier.Version, ProposedBy = actor.UserId, AccountReference = command.AccountReference.Trim(), EvidenceReference = command.EvidenceReference };
        db.PaymentAccountChangeProposals.Add(proposal);
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = supplier.LegalEntityId, Actor = actor.UserId, Action = "PaymentAccountProposed", AggregateId = proposal.Id.ToString(), Detail = command.EvidenceReference });
        await db.SaveChangesAsync();
        return Ok(new { proposal.Id, proposal.Version, proposal.SupplierVersion, proposal.ProposedBy });
    }

    [HttpPost("payment-account-proposals/{proposalId:guid}/approve")]
    public async Task<IActionResult> ApproveAccount(Guid proposalId, AccountApprovalCommand command)
    {
        actor.RequireRole(ProcurementRoles.Approver, ProcurementRoles.Admin);
        await using var transaction = await CommandTransaction.BeginAsync(db);
        var scopes = actor.LegalEntities.ToArray();
        var proposal = await db.PaymentAccountChangeProposals.SingleOrDefaultAsync(x => x.Id == proposalId && db.Suppliers.Any(s => s.Id == x.SupplierId && scopes.Contains(s.LegalEntityId)));
        if (proposal is null) return NotFound();
        if (proposal.ProposedBy == actor.UserId) return Forbid();
        if (proposal.Version != command.ExpectedVersion || proposal.ApprovedBy is not null) return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.VerificationReference)) return BadRequest(new { code = "INDEPENDENT_VERIFICATION_REQUIRED" });
        var supplier = await db.Suppliers.SingleAsync(x => x.Id == proposal.SupplierId);
        if (supplier.Version != proposal.SupplierVersion || supplier.Status != SupplierStatus.Verified) return Conflict(new { code = "SUPPLIER_CHANGED" });
        supplier.PaymentAccountReference = proposal.AccountReference; supplier.Version++; Snapshot(supplier, "PaymentAccountApproved", command.VerificationReference);
        proposal.ApprovedBy = actor.UserId; proposal.ApprovedAtUtc = DateTimeOffset.UtcNow; proposal.VerificationReference = command.VerificationReference; proposal.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = supplier.LegalEntityId, Actor = actor.UserId, Action = "PaymentAccountApproved", AggregateId = proposal.Id.ToString(), Detail = command.VerificationReference });
        await db.SaveChangesAsync(); await transaction.CommitAsync();
        return Ok(new { proposal.Id, proposal.Version, proposal.ApprovedBy, supplierVersion = supplier.Version });
    }
    [HttpGet("{id:guid}/history")]
    public async Task<IActionResult> History(Guid id)
    {
        actor.RequireRole(ProcurementRoles.Buyer, ProcurementRoles.Approver, ProcurementRoles.Admin);
        var scopes = actor.LegalEntities.ToArray();
        if (!await db.Suppliers.AnyAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId))) return NotFound();
        return Ok(await db.SupplierSnapshots.AsNoTracking().Where(x => x.SupplierId == id).OrderBy(x => x.SupplierVersion).Select(x => new { x.Id, x.SupplierVersion, x.Action, x.Actor, x.Reason, x.SnapshotJson, x.RecordedAtUtc }).ToListAsync());
    }
    private void Snapshot(Supplier supplier, string action, string reason) => db.SupplierSnapshots.Add(new SupplierSnapshot
    {
        SupplierId = supplier.Id, SupplierVersion = supplier.Version, Actor = actor.UserId, Action = action, Reason = reason,
        SnapshotJson = System.Text.Json.JsonSerializer.Serialize(new { supplier.Code, supplier.Name, supplier.CountryCode, supplier.TaxIdentity, status = supplier.Status.ToString(), supplier.PaymentAccountReference })
    });

}
public sealed record BlockSupplierCommand(int ExpectedVersion, string Reason);
public sealed record AccountProposalCommand(int ExpectedVersion, string AccountReference, string EvidenceReference);
public sealed record AccountApprovalCommand(int ExpectedVersion, string VerificationReference);
public sealed record CreateSupplier(string LegalEntityId, string Code, string Name, string CountryCode, string TaxIdentity);
public sealed record VersionCommand(int ExpectedVersion);
public sealed record SupplierDto(Guid Id, string Code, string Name, SupplierStatus Status, int Version);
