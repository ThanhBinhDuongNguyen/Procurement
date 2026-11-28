using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;
using Procurement.Api.Security;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/procurement/imports")]
public sealed class ImportsController(ProcurementDbContext db, ICurrentActor actor) : ControllerBase
{
    private static readonly string[] SkuHeaders = ["legalEntityId", "skuId", "name", "uom", "serialRequired"];
    private static readonly string[] PoHeaders = ["legalEntityId", "vendorId", "poId", "poVersion", "poLineId", "warehouseId", "skuId", "qty", "unitPriceMinor", "currency"];
    [HttpPost("sku-csv/preview")]
    public async Task<IActionResult> PreviewSkuCsv(SkuCsvCommand command)
    {
        actor.RequireLegalEntity(command.LegalEntityId); actor.RequireRole(ProcurementRoles.Admin);
        var rows = ReceiptCsvReader.Read(command.Csv, SkuHeaders).Select(row => new ImportRow(row.Fields[1], "Sku", JsonSerializer.Serialize(new SkuImport(row.Fields[0], row.Fields[1], row.Fields[2], row.Fields[3], row.Fields[4], command.QuantityStep), new JsonSerializerOptions(JsonSerializerDefaults.Web)))).ToArray();
        return await Preview(new ImportCommand(command.LegalEntityId, rows, command.Csv, command.CorrectionOfBatchId, command.CorrectionExpectedVersion, command.CorrectionReason));
    }
    [HttpPost("po-csv/preview")]
    public async Task<IActionResult> PreviewPoCsv(PoCsvCommand command)
    {
        actor.RequireLegalEntity(command.LegalEntityId); actor.RequireRole(ProcurementRoles.Buyer);
        var physical = ReceiptCsvReader.Read(command.Csv, PoHeaders); foreach (var warehouse in physical.Select(x => x.Fields[5]).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct()) actor.RequireWarehouse(warehouse); var rows = new List<ImportRow>();
        foreach (var group in physical.GroupBy(x => (Entity: x.Fields[0], Po: x.Fields[2])))
        {
            var originals = group.ToArray(); var unique = originals.DistinctBy(x => JsonSerializer.Serialize(x.Fields)).ToArray(); var first = unique[0].Fields;
            var valid = unique.All(x => x.Fields.All(field => !string.IsNullOrWhiteSpace(field)) && new[] { 0, 1, 2, 3, 5, 9 }.All(index => x.Fields[index] == first[index]));
            var lines = new List<PoImportLine>();
            foreach (var source in unique)
            {
                var f = source.Fields;
                if (!decimal.TryParse(f[7], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var qty) || !long.TryParse(f[8], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var price)) { valid = false; continue; }
                lines.Add(new PoImportLine(f[4], f[6], qty, price, command.ApprovedRequestLines?.GetValueOrDefault(f[4])));
            }
            valid &= int.TryParse(first[3], out var version) && version > 0 && lines.Select(x => x.SourceLineCode).Distinct().Count() == lines.Count;
            var raw = valid ? JsonSerializer.Serialize(new PoImport(first[0], first[1], first[2], version, first[5], first[9], command.PaymentTerms, lines), new JsonSerializerOptions(JsonSerializerDefaults.Web)) : JsonSerializer.Serialize(new { invalidAggregate = true, sourceRows = originals.Select(x => x.Fields) });
            rows.Add(new ImportRow(group.Key.Po, "PurchaseOrder", raw));
            for (var duplicate = 0; duplicate < originals.Length - unique.Length; duplicate++) rows.Add(new ImportRow(group.Key.Po, "PurchaseOrder", raw));
        }
        return await Preview(new ImportCommand(command.LegalEntityId, rows, command.Csv, command.CorrectionOfBatchId, command.CorrectionExpectedVersion, command.CorrectionReason));
    }
    [HttpPost("receipt-csv/preview")]
    public async Task<IActionResult> PreviewCsv(ReceiptCsvCommand command)
    {
        actor.RequireLegalEntity(command.LegalEntityId); actor.RequireRole(ProcurementRoles.WarehouseQc);
        var physical = ReceiptCsvReader.Read(command.Csv);
        var aggregates = new List<ImportRow>();
        foreach (var group in physical.GroupBy(x => JsonSerializer.Serialize(new { grn = x.Fields[0], qc = x.Fields[1] })))
        {
            var originals = group.ToArray();
            var unique = originals.DistinctBy(x => JsonSerializer.Serialize(x.Fields)).ToArray();
            var valid = unique.All(x => x.Fields.All(field => !string.IsNullOrWhiteSpace(field))) && unique.Select(x => x.Fields[2]).Distinct().Count() == 1;
            var mapped = true;
            PurchaseOrder? order = valid ? await db.VisibleOrders(actor).AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x => x.LegalEntityId == command.LegalEntityId && x.Code == unique[0].Fields[2]) : null;
            if (order is null) mapped = false;
            var lines = new List<QcLine>();
            foreach (var row in unique)
            {
                var fields = row.Fields;
                if (!decimal.TryParse(fields[5], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var counted) || !decimal.TryParse(fields[6], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var accepted) || !decimal.TryParse(fields[7], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var rejected)) { valid = false; continue; }
                var matches = order?.Lines.Where(x => x.Id.ToString() == fields[3] || x.SourceLineCode == fields[3]).ToArray() ?? [];
                if (matches.Length != 1) { mapped = false; continue; }
                var line = matches[0];
                if (line.SkuId != fields[4]) valid = false;
                if (line.SerialRequired) mapped = false;
                lines.Add(new QcLine(line.Id, counted, accepted, rejected, fields[8]));
            }
            var raw = valid
                ? JsonSerializer.Serialize(new QcCommand(command.LegalEntityId, unique[0].Fields[0], unique[0].Fields[1], mapped ? order!.Id : Guid.Empty, lines), new JsonSerializerOptions(JsonSerializerDefaults.Web))
                : JsonSerializer.Serialize(new { invalidAggregate = true, sourceRows = originals.Select(x => new { x.RowNumber, x.Fields }) });
            aggregates.Add(new ImportRow(group.Key, "Receipt", raw));
            // An exact physical duplicate must not contribute quantity a second time.
            for (var duplicate = 0; duplicate < originals.Length - unique.Length; duplicate++) aggregates.Add(new ImportRow(group.Key, "Receipt", raw));
        }
        return await Preview(new ImportCommand(command.LegalEntityId, aggregates, command.Csv, command.CorrectionOfBatchId, command.CorrectionExpectedVersion, command.CorrectionReason));
    }
    [HttpPost("preview")]
    public async Task<IActionResult> Preview(ImportCommand command)
    {
        actor.RequireLegalEntity(command.LegalEntityId); RequireKinds(command.Rows.Select(x => x.Kind));
        if (command.Rows.Count is < 1 or > 1000) return BadRequest(new { code = "BATCH_SIZE_INVALID" });
        var checksum = IdempotencyFilter.Hash(JsonSerializer.SerializeToElement(command));
        var existing = await db.ImportBatches.SingleOrDefaultAsync(x => x.LegalEntityId == command.LegalEntityId && x.Checksum == checksum);
        if (existing is not null) return await CanReadBatch(existing) ? Ok(await Result(existing)) : NotFound();
        ImportBatch? original = null;
        if (command.CorrectionOfBatchId is not null)
        {
            original = await db.ImportBatches.SingleOrDefaultAsync(x => x.Id == command.CorrectionOfBatchId && x.LegalEntityId == command.LegalEntityId);
            if (original is null || !await CanReadBatch(original)) return NotFound();
            var originalKinds = await db.ImportEvidence.Where(x => x.ImportBatchId == original.Id).Select(x => x.Kind).Distinct().ToListAsync(); RequireKinds(originalKinds);
            if (originalKinds.Any(x => x is "Receipt" or "Sku" or "PurchaseOrder") && !originalKinds.Order().SequenceEqual(command.Rows.Select(x => x.Kind).Distinct().Order())) return BadRequest(new { code = "CORRECTION_KIND_MISMATCH" });
            if (original.Status == "Committed") return Conflict(new { code = "COMMITTED_IMPORT_REQUIRES_DOMAIN_CORRECTION" });
            if (original.Status != "Previewed" || original.Version != command.CorrectionExpectedVersion) return Conflict(new { code = "CORRECTION_VERSION_OR_STATE_CONFLICT" });
            if (string.IsNullOrWhiteSpace(command.CorrectionReason)) return BadRequest(new { code = "CORRECTION_REASON_REQUIRED" });
            original.Status = "Superseded"; original.Version++;
        }
        var batch = new ImportBatch { LegalEntityId = command.LegalEntityId, Checksum = checksum, Status = "Previewed", OriginalSource = command.OriginalSource, CorrectionOfBatchId = original?.Id, CorrectionReason = command.CorrectionReason }; db.ImportBatches.Add(batch);
        var seen = new Dictionary<string, string>();
        for (var index = 0; index < command.Rows.Count; index++)
        {
            var input = command.Rows[index]; var hash = RawHash(input.Raw);
            var row = new ImportEvidence { ImportBatchId = batch.Id, RowNumber = index + 1, ExternalId = input.ExternalId ?? "", Kind = input.Kind ?? "", Raw = input.Raw ?? "", Hash = hash, Status = "Rejected" };
            var classification = await Classify(command.LegalEntityId, row); row.Status = classification.Status; row.ErrorCode = classification.Error;
            var sourceKey = JsonSerializer.Serialize(new { row.Kind, row.ExternalId });
            if (seen.TryGetValue(sourceKey, out var prior)) { row.Status = prior == hash ? "Duplicate" : "Rejected"; row.ErrorCode = prior == hash ? null : "SOURCE_CONFLICT"; }
            else seen[sourceKey] = hash;
            db.ImportEvidence.Add(row);
        }
        // A source identity with different contents in the same file invalidates all its occurrences.
        foreach (var group in db.ChangeTracker.Entries<ImportEvidence>().Where(x => x.Entity.ImportBatchId == batch.Id).Select(x => x.Entity).GroupBy(x => (x.Kind, x.ExternalId)))
            if (group.Select(x => x.Hash).Distinct().Count() > 1) foreach (var row in group) { row.Status = "Rejected"; row.ErrorCode = "SOURCE_CONFLICT"; }
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = batch.LegalEntityId, Actor = actor.UserId, AggregateId = batch.Id.ToString(), Action = original is null ? "ImportPreviewed" : "ImportCorrectionPreviewed", Detail = JsonSerializer.Serialize(new { batch.Checksum, batch.CorrectionOfBatchId, batch.CorrectionReason }) });
        await db.SaveChangesAsync(); return Ok(await Result(batch));
    }

    [HttpPost("{id:guid}/commit")]
    public async Task<IActionResult> Commit(Guid id, CommitImport command)
    {
        var scopes = actor.LegalEntities.ToArray();
        await using var tx = await CommandTransaction.BeginAsync(db);
        var batch = await db.ImportBatches.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (batch is null || !await CanReadBatch(batch)) return NotFound();
        if (batch.Checksum != command.Checksum) return Conflict(new { code = "PREVIEW_CHECKSUM_CHANGED" });
        var rows = await db.ImportEvidence.Where(x => x.ImportBatchId == id).OrderBy(x => x.RowNumber).ToListAsync();
        RequireKinds(rows.Select(x => x.Kind));
        if (batch.Status == "Committed") return Ok(await Result(batch));
        if (batch.Status != "Previewed") return Conflict(new { code = "BATCH_STATE_CONFLICT" });
        if (batch.Version != command.ExpectedVersion) return Conflict(new { code = "VERSION_CONFLICT" });
        foreach (var row in rows.Where(x => x.Status == "Accepted"))
        {
            var classification = await Classify(batch.LegalEntityId, row);
            if (classification.Status == "Duplicate") { row.Status = "Duplicate"; continue; }
            if (classification.Status != "Accepted") return Conflict(new { code = "PREVIEW_STALE", row = row.RowNumber, reasonCode = classification.Error });
            IActionResult result;
            if (row.Kind == "Sku")
            {
                var value = ParseValue<SkuImport>(row.Raw)!;
                result = await new CatalogController(db, actor).Create(new CatalogCommand(value.LegalEntityId, value.SkuId, value.Name, value.Uom, value.QuantityStep!, bool.Parse(value.SerialRequired)));
            }
            else if (row.Kind == "PurchaseOrder")
            {
                var value = ParseValue<PoImport>(row.Raw)!;
                var ids = value.Lines.Select(x => x.SkuId).Distinct().ToArray(); var items = await db.CatalogItems.Where(x => x.LegalEntityId == batch.LegalEntityId && ids.Contains(x.SkuId)).ToDictionaryAsync(x => x.SkuId);
                var supplier = await db.Suppliers.SingleAsync(x => x.LegalEntityId == batch.LegalEntityId && x.Code == value.VendorId);
                result = await new OrdersController(db, actor) { ControllerContext = ControllerContext }.Create(new CreateOrder(batch.LegalEntityId, value.PoId, supplier.Id, value.WarehouseId, value.Currency, value.Lines.Select(x => new CreateOrderLine(x.SkuId, items[x.SkuId].Uom, x.Quantity, x.UnitPriceMinor, x.PurchaseRequestLineId, x.SourceLineCode)).ToArray(), value.PaymentTerms!));
            }
            else result = await new ReceiptsController(db, actor).Confirm(Parse(row.Raw)!);
            if (result is not (OkObjectResult or ContentResult or CreatedResult)) return Conflict(new { code = "AGGREGATE_COMMIT_FAILED", row = row.RowNumber });
            row.Status = result is ContentResult ? "Duplicate" : "Applied";
            db.CommittedImportSources.Add(new CommittedImportSource { LegalEntityId = batch.LegalEntityId, Kind = row.Kind, ExternalId = row.ExternalId, Hash = row.Hash, ImportEvidenceId = row.Id });
        }
        batch.Status = "Committed"; batch.Version++; batch.Accepted = rows.Count(x => x.Status == "Applied"); batch.Rejected = rows.Count(x => x.Status == "Rejected");
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = batch.LegalEntityId, Actor = actor.UserId, Action = "ImportCommitted", AggregateId = id.ToString(), Detail = batch.Checksum });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(await Result(batch));
    }

    [HttpGet("{id:guid}/rows")]
    public async Task<IActionResult> Rows(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var batch = await db.ImportBatches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (batch is null || !await CanReadBatch(batch)) return NotFound();
        return Ok(await db.ImportEvidence.AsNoTracking().Where(x => x.ImportBatchId == id).OrderBy(x => x.RowNumber).Select(x => new { x.Id, x.RowNumber, x.ExternalId, x.Kind, x.Status, x.ErrorCode, x.Raw }).ToListAsync());
    }
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var batch = await db.ImportBatches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        return batch is null || !await CanReadBatch(batch) ? NotFound() : Ok(await Result(batch));
    }
    [HttpPost("{id:guid}/revalidate")]
    public async Task<IActionResult> Revalidate(Guid id, RevalidateImport command)
    {
        var scopes = actor.LegalEntities.ToArray(); await using var tx = await CommandTransaction.BeginAsync(db);
        var batch = await db.ImportBatches.SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (batch is null || !await CanReadBatch(batch)) return NotFound();
        var rows = await db.ImportEvidence.Where(x => x.ImportBatchId == id).ToListAsync(); RequireKinds(rows.Select(x => x.Kind));
        if (batch.Version != command.ExpectedVersion || batch.Status != "Previewed") return Conflict(new { code = "VERSION_OR_STATE_CONFLICT" });
        if (string.IsNullOrWhiteSpace(command.EvidenceReference)) return BadRequest(new { code = "REVALIDATION_EVIDENCE_REQUIRED" });
        foreach (var row in rows) { var classification = await Classify(batch.LegalEntityId, row); row.Status = classification.Status; row.ErrorCode = classification.Error; }
        foreach (var group in rows.GroupBy(x => (x.Kind, x.ExternalId)))
        {
            if (group.Select(x => x.Hash).Distinct().Count() > 1) foreach (var row in group) { row.Status = "Rejected"; row.ErrorCode = "SOURCE_CONFLICT"; }
            else foreach (var row in group.OrderBy(x => x.RowNumber).Skip(1)) { row.Status = "Duplicate"; row.ErrorCode = null; }
        }
        batch.Version++;
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = batch.LegalEntityId, Actor = actor.UserId, AggregateId = id.ToString(), Action = "ImportRevalidated", Detail = command.EvidenceReference });
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(await Result(batch));
    }

    private async Task<(string Status, string? Error)> Classify(string entity, ImportEvidence row)
    {
        if (string.IsNullOrWhiteSpace(row.ExternalId) || row.Kind is not ("Receipt" or "Sku" or "PurchaseOrder")) return ("Rejected", "SOURCE_ID_OR_KIND_INVALID");
        if (!await CanAccessRow(entity, row.Kind, row.Raw, true)) return ("Rejected", "WAREHOUSE_SCOPE_DENIED");
        var source = await db.CommittedImportSources.SingleOrDefaultAsync(x => x.LegalEntityId == entity && x.Kind == row.Kind && x.ExternalId == row.ExternalId);
        if (source is not null) return source.Hash == row.Hash ? ("Duplicate", null) : ("Rejected", "SOURCE_CONFLICT");
        if (row.Kind == "Sku") return await ClassifySku(entity, row);
        if (row.Kind == "PurchaseOrder") return await ClassifyPo(entity, row);
        var command = Parse(row.Raw);
        if (command is null || command.Lines is null || string.IsNullOrWhiteSpace(command.GrnId) || string.IsNullOrWhiteSpace(command.QcId) || command.LegalEntityId != entity) return ("Rejected", "RECEIPT_INVALID_OR_SCOPE_MISMATCH");
        var order = await db.PurchaseOrders.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == command.PurchaseOrderId && x.LegalEntityId == entity);
        if (order is null) return ("Pending", "PO_MAPPING_REQUIRED");
        var authority = await db.SourceAuthorities.AsNoTracking().SingleOrDefaultAsync(x => x.LegalEntityId == entity && x.WarehouseId == order.WarehouseId);
        if (authority is not null && (authority.Frozen || authority.Mode != "Standalone" || authority.Writer != "Procurement")) return ("Pending", "LOCAL_WRITER_LOCKED");
        try { ReceiptRules.Validate(order, command.Lines.Select(x => (x.PurchaseOrderLineId, x.Counted, x.Accepted, x.Rejected, x.EvidenceReference)).ToArray()); }
        catch (ArgumentException) { return ("Rejected", "QC_RULE_VIOLATION"); }
        return ("Accepted", null);
    }
    private void RequireKinds(IEnumerable<string> kinds)
    {
        actor.RequireRole(ProcurementRoles.Admin, ProcurementRoles.Buyer, ProcurementRoles.WarehouseQc);
        foreach (var kind in kinds.Distinct())
        {
            if (kind == "Sku") actor.RequireRole(ProcurementRoles.Admin);
            else if (kind == "PurchaseOrder") actor.RequireRole(ProcurementRoles.Buyer);
            else if (kind == "Receipt") actor.RequireRole(ProcurementRoles.WarehouseQc);
        }
    }
    private async Task<(string Status, string? Error)> ClassifySku(string entity, ImportEvidence row)
    {
        var value = ParseValue<SkuImport>(row.Raw);
        if (value is null || value.LegalEntityId != entity || value.SkuId != row.ExternalId || new[] { value.SkuId, value.Name, value.Uom }.Any(string.IsNullOrWhiteSpace) || value.SkuId != value.SkuId.Trim() || value.Uom != value.Uom.Trim() || !bool.TryParse(value.SerialRequired, out var serial)) return ("Rejected", "SKU_INVALID_OR_SCOPE_MISMATCH");
        if (string.IsNullOrWhiteSpace(value.QuantityStep)) return ("Pending", "QUANTITY_STEP_POLICY_REQUIRED");
        if (!decimal.TryParse(value.QuantityStep, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var step) || step <= 0) return ("Rejected", "QUANTITY_STEP_INVALID");
        var current = await db.CatalogItems.AsNoTracking().SingleOrDefaultAsync(x => x.LegalEntityId == entity && x.SkuId == value.SkuId);
        if (current is not null) return current.Name == value.Name.Trim() && current.Uom == value.Uom && current.SerialRequired == serial && current.QuantityStep == step ? ("Duplicate", null) : ("Rejected", "SKU_REVISION_REVIEW_REQUIRED");
        return ("Accepted", null);
    }
    private async Task<(string Status, string? Error)> ClassifyPo(string entity, ImportEvidence row)
    {
        var value = ParseValue<PoImport>(row.Raw);
        if (value is null || value.LegalEntityId != entity || value.PoId != row.ExternalId || value.SourceVersion < 1 || value.Currency?.Length != 3 || value.Lines is null || value.Lines.Count == 0 || new[] { value.VendorId, value.PoId, value.WarehouseId }.Any(string.IsNullOrWhiteSpace) || value.Lines.Any(x => x.Quantity <= 0 || x.UnitPriceMinor < 0 || string.IsNullOrWhiteSpace(x.SourceLineCode) || string.IsNullOrWhiteSpace(x.SkuId)) || value.Lines.Select(x => x.SourceLineCode).Distinct().Count() != value.Lines.Count) return ("Rejected", "PO_INVALID_OR_SCOPE_MISMATCH");
        if (await db.PurchaseOrders.AnyAsync(x => x.LegalEntityId == entity && x.Code == value.PoId)) return ("Pending", "PO_ALREADY_EXISTS_REVIEW_REQUIRED");
        var supplier = await db.Suppliers.AsNoTracking().SingleOrDefaultAsync(x => x.LegalEntityId == entity && x.Code == value.VendorId);
        if (supplier is null) return ("Pending", "SUPPLIER_MAPPING_REQUIRED");
        if (supplier.Status != SupplierStatus.Verified) return ("Rejected", "SUPPLIER_NOT_VERIFIED");
        if (string.IsNullOrWhiteSpace(value.PaymentTerms)) return ("Pending", "PAYMENT_TERMS_APPROVAL_REQUIRED");
        var authority = await db.SourceAuthorities.AsNoTracking().SingleOrDefaultAsync(x => x.LegalEntityId == entity && x.WarehouseId == value.WarehouseId);
        if (authority?.Frozen == true) return ("Pending", "SOURCE_FROZEN");
        foreach (var group in value.Lines.GroupBy(x => x.PurchaseRequestLineId))
        {
            if (group.Key is null || group.Key == Guid.Empty) return ("Pending", "APPROVED_PR_MAPPING_REQUIRED");
            var source = await db.PurchaseRequestLines.AsNoTracking().SingleOrDefaultAsync(x => x.Id == group.Key);
            if (source is null) return ("Pending", "APPROVED_PR_MAPPING_REQUIRED");
            var request = await db.PurchaseRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == source.PurchaseRequestId && x.LegalEntityId == entity);
            if (request is null) return ("Rejected", "PR_SCOPE_MISMATCH");
            if (request.Status != RequestStatus.Approved || request.Currency != value.Currency) return ("Pending", "PR_APPROVAL_OR_CURRENCY_REQUIRED");
            if (group.Any(x => x.SkuId != source.SkuId || x.UnitPriceMinor != source.EstimatedUnitPriceMinor)) return ("Rejected", "PR_REAPPROVAL_REQUIRED");
            var catalog = await db.CatalogItems.AsNoTracking().SingleOrDefaultAsync(x => x.LegalEntityId == entity && x.SkuId == source.SkuId);
            if (catalog is null) return ("Pending", "SKU_MAPPING_REQUIRED");
            if (group.Any(x => !catalog.Accepts(source.Uom, x.Quantity))) return ("Rejected", "SKU_UOM_OR_QUANTITY_STEP_INVALID");
            var existing = await db.PurchaseOrderLines.AsNoTracking().Where(x => x.PurchaseRequestLineId == source.Id && db.PurchaseOrders.Any(o => o.Id == x.PurchaseOrderId && o.Status != OrderStatus.Cancelled)).ToListAsync();
            if (existing.Sum(x => x.EffectiveOrderedQuantity) + group.Sum(x => x.Quantity) > source.RequestedQuantity) return ("Rejected", "PR_QUANTITY_EXCEEDED");
        }
        return ("Accepted", null);
    }
    private static T? ParseValue<T>(string raw) { try { return JsonSerializer.Deserialize<T>(raw, new JsonSerializerOptions(JsonSerializerDefaults.Web) { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString }); } catch (JsonException) { return default; } }
    private static QcCommand? Parse(string raw) => ParseValue<QcCommand>(raw);
    private async Task<bool> CanReadBatch(ImportBatch batch)
    {
        var rows = await db.ImportEvidence.AsNoTracking().Where(x => x.ImportBatchId == batch.Id).Select(x => new { x.Kind, x.Raw }).ToListAsync();
        RequireKinds(rows.Select(x => x.Kind));
        var ownsEvidence = actor.Warehouses.Contains("*") || await db.AuditEvents.AnyAsync(x => x.LegalEntityId == batch.LegalEntityId && x.AggregateId == batch.Id.ToString() && x.Actor == actor.UserId && (x.Action == "ImportPreviewed" || x.Action == "ImportCorrectionPreviewed"));
        foreach (var row in rows) if (!await CanAccessRow(batch.LegalEntityId, row.Kind, row.Raw, ownsEvidence)) return false;
        return true;
    }
    private async Task<bool> CanAccessRow(string entity, string kind, string raw, bool ownsUnmappedEvidence)
    {
        if (kind == "Sku") return true;
        if (kind == "PurchaseOrder")
        {
            var po = ParseValue<PoImport>(raw);
            return string.IsNullOrWhiteSpace(po?.WarehouseId) ? ownsUnmappedEvidence : actor.CanAccessWarehouse(po.WarehouseId);
        }
        if (kind == "Receipt")
        {
            var receipt = Parse(raw);
            if (receipt is null || receipt.PurchaseOrderId == Guid.Empty) return ownsUnmappedEvidence;
            return await db.VisibleOrders(actor).AnyAsync(x => x.Id == receipt.PurchaseOrderId && x.LegalEntityId == entity);
        }
        return ownsUnmappedEvidence;
    }
    [HttpGet("{id:guid}/error-file")]
    public async Task<IActionResult> ErrorFile(Guid id)
    {
        var scopes = actor.LegalEntities.ToArray();
        var batch = await db.ImportBatches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && scopes.Contains(x.LegalEntityId));
        if (batch is null || !await CanReadBatch(batch)) return NotFound();
        var rows = await db.ImportEvidence.AsNoTracking().Where(x => x.ImportBatchId == id && (x.Status == "Rejected" || x.Status == "Pending")).OrderBy(x => x.RowNumber).ToListAsync();
        var csv = new System.Text.StringBuilder("rowNumber,externalId,kind,status,errorCode,raw\r\n");
        foreach (var row in rows) csv.AppendLine(string.Join(',', row.RowNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), CsvExport.Text(row.ExternalId), CsvExport.Text(row.Kind), CsvExport.Text(row.Status), CsvExport.Text(row.ErrorCode), CsvExport.Text(row.Raw)));
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = batch.LegalEntityId, Actor = actor.UserId, Action = "ImportErrorsDownloaded", AggregateId = id.ToString(), Detail = batch.Checksum }); await db.SaveChangesAsync();
        return File(System.Text.Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", "import-errors.csv");
    }
    private static string RawHash(string raw) { try { using var json = JsonDocument.Parse(raw); return IdempotencyFilter.Hash(json.RootElement); } catch (JsonException) { return IdempotencyFilter.Hash(JsonSerializer.SerializeToElement(raw)); } }
    private async Task<object> Result(ImportBatch batch)
    {
        var rows = await db.ImportEvidence.AsNoTracking().Where(x => x.ImportBatchId == batch.Id).Select(x => x.Status).ToListAsync();
        return new { batch.Id, batch.LegalEntityId, batch.Checksum, batch.Status, batch.Version, batch.CorrectionOfBatchId, batch.CorrectionReason, correctedByBatchId = await db.ImportBatches.Where(x => x.CorrectionOfBatchId == batch.Id).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(), total = rows.Count, accepted = rows.Count(x => x is "Accepted" or "Applied"), duplicate = rows.Count(x => x == "Duplicate"), rejected = rows.Count(x => x == "Rejected"), pending = rows.Count(x => x == "Pending") };
    }
}
public sealed record ImportCommand(string LegalEntityId, IReadOnlyList<ImportRow> Rows, string? OriginalSource = null, Guid? CorrectionOfBatchId = null, int? CorrectionExpectedVersion = null, string? CorrectionReason = null);
public sealed record ImportRow(string ExternalId, string Kind, string Raw);
public sealed record CommitImport(int ExpectedVersion, string Checksum);
public sealed record ReceiptCsvCommand(string LegalEntityId, string Csv, Guid? CorrectionOfBatchId = null, int? CorrectionExpectedVersion = null, string? CorrectionReason = null);
public sealed record SkuCsvCommand(string LegalEntityId, string Csv, string? QuantityStep = null, Guid? CorrectionOfBatchId = null, int? CorrectionExpectedVersion = null, string? CorrectionReason = null);
public sealed record SkuImport(string LegalEntityId, string SkuId, string Name, string Uom, string SerialRequired, string? QuantityStep);
public sealed record PoCsvCommand(string LegalEntityId, string Csv, Dictionary<string, Guid>? ApprovedRequestLines = null, string? PaymentTerms = null, Guid? CorrectionOfBatchId = null, int? CorrectionExpectedVersion = null, string? CorrectionReason = null);
public sealed record PoImport(string LegalEntityId, string VendorId, string PoId, int SourceVersion, string WarehouseId, string Currency, string? PaymentTerms, IReadOnlyList<PoImportLine> Lines);
public sealed record PoImportLine(string SourceLineCode, string SkuId, decimal Quantity, long UnitPriceMinor, Guid? PurchaseRequestLineId);
public sealed record RevalidateImport(int ExpectedVersion, string EvidenceReference);
