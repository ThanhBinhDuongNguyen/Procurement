using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;
using System.Text.Json;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/sources")]
public sealed class SourcesController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    [HttpGet("{id:guid}/drain-status")]
    public async Task<IActionResult> DrainStatus(Guid id)
    {
        actor.RequireRole(ProcurementRoles.Admin, ProcurementRoles.Approver);
        var scopes = actor.LegalEntities.ToArray();
        var authority = await db.SourceAuthorities.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && (actor.Warehouses.Contains("*") || actor.Warehouses.Contains(x.WarehouseId)));
        return authority is null ? NotFound() : Ok(await SourceDrain.InspectAsync(db, authority));
    }
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string legalEntityId)
    {
        actor.RequireLegalEntity(legalEntityId);
        return Ok(await db.SourceAuthorities.AsNoTracking().Where(x => x.LegalEntityId == legalEntityId && (actor.Warehouses.Contains("*") || actor.Warehouses.Contains(x.WarehouseId)))
            .Select(x => new { x.Id, x.WarehouseId, x.Mode, x.Writer, x.Frozen, x.Checkpoint, x.Version }).ToListAsync());
    }
    [HttpGet("{id:guid}/switch-proposals")]
    public async Task<IActionResult> Proposals(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        if (!await db.SourceAuthorities.AnyAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && (actor.Warehouses.Contains("*") || actor.Warehouses.Contains(x.WarehouseId)))) return NotFound();
        var fullScope = actor.Warehouses.Contains("*");
        return Ok(await db.SourceSwitchProposals.AsNoTracking().Where(x => x.SourceAuthorityId == id).Select(x => new { x.Id, x.Stage, x.Version, x.ProposedBy, x.Checkpoint, manifestJson = fullScope ? x.ManifestJson : "{}", mappingJson = fullScope ? x.MappingJson : "{}", drainEvidence = fullScope ? x.DrainEvidence : null, reconciliationEvidence = fullScope ? x.ReconciliationEvidence : null, x.ApprovedBy }).ToListAsync());
    }
    [HttpPost("authority")]
    public async Task<IActionResult> Initialize(AuthorityCommand command)
    {
        actor.RequireLegalEntity(command.LegalEntityId); actor.RequireRole(ProcurementRoles.Admin); actor.RequireWarehouse(command.WarehouseId);
        if (string.IsNullOrWhiteSpace(command.WarehouseId) || string.IsNullOrWhiteSpace(command.Checkpoint)) return BadRequest(new { code = "AUTHORITY_SCOPE_CHECKPOINT_REQUIRED" });
        if (command.Mode != "Standalone" || command.Writer != "Procurement" || command.ExpectedVersion != 0) return BadRequest(new { code = "INITIAL_AUTHORITY_INVALID" });
        if (await db.SourceAuthorities.AnyAsync(x => x.LegalEntityId == command.LegalEntityId && x.WarehouseId == command.WarehouseId)) return Conflict(new { code = "SWITCH_PROPOSAL_REQUIRED" });
        var item = new SourceAuthority { LegalEntityId = command.LegalEntityId, WarehouseId = command.WarehouseId, Mode = "Standalone", Writer = "Procurement", Checkpoint = command.Checkpoint };
        db.SourceAuthorities.Add(item); Audit(item, item.Id, "SourceInitialized", command.Checkpoint); await db.SaveChangesAsync(); return Ok(new { item.Id, item.Version });
    }

    [HttpPost("{id:guid}/switch-proposals")]
    public async Task<IActionResult> Propose(Guid id, SwitchCommand command)
    {
        actor.RequireRole(ProcurementRoles.Admin);
        if (!actor.Warehouses.Contains("*")) return Forbid();
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var authority = await db.SourceAuthorities.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId) && (actor.Warehouses.Contains("*") || actor.Warehouses.Contains(x.WarehouseId)));
        if (authority is null) return NotFound();
        if (authority.Version != command.ExpectedVersion || authority.Frozen || authority.Mode != "Standalone") return Conflict(new { code = "VERSION_OR_AUTHORITY_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Checkpoint) || command.Mapping.Count == 0 || command.Mapping.Any(x => string.IsNullOrWhiteSpace(x.Key) || string.IsNullOrWhiteSpace(x.Value))) return BadRequest(new { code = "CHECKPOINT_MAPPING_REQUIRED" });
        authority.Frozen = true; authority.Version++;
        var proposal = new SourceSwitchProposal { SourceAuthorityId = id, AuthorityVersion = authority.Version, ProposedBy = actor.UserId, Checkpoint = command.Checkpoint, MappingJson = JsonSerializer.Serialize(command.Mapping), ManifestJson = await Manifest(authority) };
        db.SourceSwitchProposals.Add(proposal);
        Audit(authority, proposal.Id, "SourceFrozen", command.Checkpoint);
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { proposal.Id, proposal.Version, proposal.Stage, proposal.ManifestJson });
    }

    [HttpPost("switch-proposals/{id:guid}/{stage}")]
    public async Task<IActionResult> Advance(Guid id, string stage, SwitchEvidence command)
    {
        actor.RequireRole(stage == "approve" ? ProcurementRoles.Approver : ProcurementRoles.Admin);
        if (!actor.Warehouses.Contains("*")) return Forbid();
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var proposal = await db.SourceSwitchProposals.SingleOrDefaultAsync(x => x.Id == id && db.SourceAuthorities.Any(a => a.Id == x.SourceAuthorityId && scopes.Contains(a.LegalEntityId) && (actor.Warehouses.Contains("*") || actor.Warehouses.Contains(a.WarehouseId))));
        if (proposal is null) return NotFound();
        var authority = await db.SourceAuthorities.SingleAsync(x => x.Id == proposal.SourceAuthorityId);
        if (proposal.Version != command.ExpectedVersion || authority.Version != proposal.AuthorityVersion || !authority.Frozen) return Conflict(new { code = "VERSION_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.Evidence)) return BadRequest(new { code = "EVIDENCE_REQUIRED" });
        if (stage == "abort")
        {
            if (authority.Mode != "Standalone" || authority.Writer != "Procurement" || proposal.Stage is not ("Frozen" or "Drained" or "Reconciled")) return Conflict(new { code = "CUTOVER_ABORT_INVALID" });
            authority.Frozen = false; authority.Version++; proposal.Stage = "Aborted"; proposal.Version++;
            Audit(authority, id, "SourceCutoverAborted", command.Evidence);
            await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(new { proposal.Id, proposal.Stage, proposal.Version, authority.Mode, authority.Writer });
        }
        var drain = await SourceDrain.InspectAsync(db, authority);
        if (!drain.Ready) return Conflict(new { code = "SOURCE_OUTBOX_NOT_DRAINED", blockers = drain.Messages.Where(x => x.Reason != null) });
        if (stage == "drain" && proposal.Stage == "Frozen") proposal.DrainEvidence = JsonSerializer.Serialize(new { evidence = command.Evidence, snapshot = drain });
        else if (stage == "reconcile" && proposal.Stage == "Drained") proposal.ReconciliationEvidence = command.Evidence;
        else if (stage == "approve" && proposal.Stage == "Reconciled")
        {
            if (proposal.ProposedBy == actor.UserId) return Forbid();
            if (proposal.ManifestJson != await Manifest(authority)) return Conflict(new { code = "OPEN_WORK_CHANGED" });
            authority.Mode = "Connected"; authority.Writer = "WMS"; authority.Checkpoint = proposal.Checkpoint; authority.Frozen = false; authority.Version++;
            proposal.ApprovedBy = actor.UserId;
        }
        else return Conflict(new { code = "CUTOVER_STAGE_INVALID" });
        proposal.Stage = stage switch { "drain" => "Drained", "reconcile" => "Reconciled", _ => "Approved" }; proposal.Version++;
        Audit(authority, id, "Source" + proposal.Stage, command.Evidence);
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return Ok(new { proposal.Id, proposal.Stage, proposal.Version, authority.Mode, authority.Writer });
    }

    private async Task<string> Manifest(SourceAuthority authority)
    {
        var orders = await db.PurchaseOrders.AsNoTracking().Where(x => x.LegalEntityId == authority.LegalEntityId && x.WarehouseId == authority.WarehouseId && x.Status != OrderStatus.Closed && x.Status != OrderStatus.Cancelled).OrderBy(x => x.Id).Select(x => new { x.Id, x.Version }).ToListAsync();
        var exceptions = await db.ExceptionCases.AsNoTracking().Where(x => x.LegalEntityId == authority.LegalEntityId && x.Status != ExceptionStatus.Closed).OrderBy(x => x.Id).Select(x => new { x.Id, x.Version }).ToListAsync();
        var claims = await db.ReplacementClaims.AsNoTracking().Where(x => x.LegalEntityId == authority.LegalEntityId && x.Status == "Open").OrderBy(x => x.Id).Select(x => new { x.Id, x.Version }).ToListAsync();
        var returns = await db.SupplierReturns.AsNoTracking().Where(x => x.LegalEntityId == authority.LegalEntityId && x.Status == "Proposed").OrderBy(x => x.Id).Select(x => new { x.Id, x.Version }).ToListAsync();
        var catalog = await db.CatalogItems.AsNoTracking().Where(x => x.LegalEntityId == authority.LegalEntityId).OrderBy(x => x.Id).Select(x => new { x.Id, x.SkuId, x.Version }).ToListAsync();
        var receiptIds = await db.Receipts.AsNoTracking().Where(x => x.LegalEntityId == authority.LegalEntityId && db.PurchaseOrders.Any(o => o.Id == x.PurchaseOrderId && o.WarehouseId == authority.WarehouseId)).OrderBy(x => x.Id).Select(x => new { x.Id, x.GrnId, x.QcId, x.Status }).ToListAsync();
        var imports = await db.ImportBatches.AsNoTracking().Where(x => x.LegalEntityId == authority.LegalEntityId).OrderBy(x => x.Id).Select(x => new { x.Id, x.Status, x.Version, x.Checksum }).ToListAsync();
        var defects = await db.VendorDefectCases.AsNoTracking().Where(x => x.LegalEntityId == authority.LegalEntityId).OrderBy(x => x.Id).Select(x => new { x.Id, x.RmaId, x.QcId, x.PurchaseOrderLineId, x.Status }).ToListAsync();
        var defectMappings = await db.VendorDefectMappings.AsNoTracking().Where(x => db.VendorDefectCases.Any(d => d.Id == x.VendorDefectCaseId && d.LegalEntityId == authority.LegalEntityId)).OrderBy(x => x.Id).Select(x => new { x.Id, x.VendorDefectCaseId, x.PurchaseOrderLineId }).ToListAsync();
        return JsonSerializer.Serialize(new { orders, exceptions, claims, returns, catalog, receipts = receiptIds, imports, defects, defectMappings });
    }
    private void Audit(SourceAuthority authority, Guid id, string action, string evidence) => db.AuditEvents.Add(new AuditEvent { LegalEntityId = authority.LegalEntityId, AggregateId = id.ToString(), Actor = actor.UserId, Action = action, Detail = evidence });
}
public sealed record SwitchCommand(int ExpectedVersion, string Checkpoint, Dictionary<string, string> Mapping);
public sealed record SwitchEvidence(int ExpectedVersion, string Evidence);
public sealed record AuthorityCommand(string LegalEntityId, string WarehouseId, string Mode, string Writer, string Checkpoint, int ExpectedVersion);
