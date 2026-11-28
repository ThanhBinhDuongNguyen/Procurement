using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class SerialLifecycleTests
{
    [Fact]
    public async Task Physical_return_releases_only_identified_serial_and_rereceipt_preserves_both_associations()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options;
        Guid originalSerialId, receiptLineId, returnId;
        await using (var db = new ProcurementDbContext(options))
        {
            await db.Database.MigrateAsync(); var (order, line, receipt) = await Seed(db, 2, 0, "A", "B"); receiptLineId = receipt.Lines.Single().Id;
            var api = new VendorClaimsController(db, new Actor("maker"));
            Assert.IsType<OkObjectResult>(await api.ProposeReturn(new ReturnCommand(receiptLineId, order.Version, 1, "DEFECT", "return proposal")));
            var item = await db.SupplierReturns.SingleAsync(); returnId = item.Id;
            var completion = new ReturnCompletion(item.Version, order.Version, 1, 0, "carrier handover");
            Assert.IsType<UnprocessableEntityObjectResult>(await api.CompleteReturn(item.Id, completion));
            Assert.IsType<UnprocessableEntityObjectResult>(await api.CompleteReturn(item.Id, completion with { AcceptedSerials = new[] { "UNKNOWN" } }));
            Assert.Equal(2, await db.ReceiptSerials.CountAsync(x => x.IsActive));
            Assert.IsType<OkObjectResult>(await api.CompleteReturn(item.Id, completion with { AcceptedSerials = new[] { "A" } }));
            var original = await db.ReceiptSerials.SingleAsync(x => x.Value == "A"); originalSerialId = original.Id;
            Assert.False(original.IsActive); Assert.Equal(1m, line.OpenQuantity);
            Assert.IsType<ConflictObjectResult>(await api.CompleteReturn(item.Id, completion with { ExpectedVersion = item.Version, ExpectedOrderVersion = order.Version, AcceptedSerials = new[] { "A" } }));
            var qc = new ReceiptsController(db, new Actor("qc"));
            Assert.IsType<ConflictObjectResult>(await qc.Confirm(new QcCommand("LE", "DUP", "DUP", order.Id, new[] { new QcLine(line.Id, 1, 1, 0, "duplicate active", new[] { "B" }) })));
            Assert.IsType<OkObjectResult>(await qc.Confirm(new QcCommand("LE", "RERECEIVED", "QC2", order.Id, new[] { new QcLine(line.Id, 1, 1, 0, "new inspection", new[] { "A" }) })));
            Assert.Equal(0m, line.OpenQuantity); Assert.Equal(3m, line.AcceptedQuantity); Assert.Equal(1m, line.ReturnedAcceptedQuantity);
            Assert.Equal(3, await db.ReceiptSerials.CountAsync()); Assert.Equal(2, await db.ReceiptSerials.CountAsync(x => x.IsActive));
        }
        await using (var reopened = new ProcurementDbContext(options))
        {
            var history = await reopened.SerialDeactivations.SingleAsync(); Assert.Equal(originalSerialId, history.ReceiptSerialId); Assert.Equal(returnId, history.SupplierReturnId); Assert.Null(history.ReceiptCorrectionId); Assert.Equal("carrier handover", history.EvidenceReference);
            var original = await reopened.ReceiptSerials.SingleAsync(x => x.Id == originalSerialId); Assert.Equal(receiptLineId, original.ReceiptLineId); Assert.False(original.IsActive);
            Assert.Single(await reopened.ReceiptSerials.Where(x => x.Value == "A" && x.IsActive).ToListAsync());
            original.IsActive = true; await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Serial_correction_has_independent_review_and_immutable_old_associations()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var (order, line, receipt) = await Seed(db, 2, 1, "A", "B"); var originalLine = receipt.Lines.Single();
        var maker = new ReceiptCorrectionsController(db, new Actor("maker")); var checker = new ReceiptCorrectionsController(db, new Actor("checker"));
        var command = new CorrectionCommand(order.Version, "C1", "C1", "serial reinspection", "photos", new[] { new QcLine(line.Id, 3, 2, 1, "corrected", new[] { "A", "C" }) });
        Assert.IsType<UnprocessableEntityObjectResult>(await maker.Propose(receipt.Id, command with { Lines = new[] { new QcLine(line.Id, 3, 2, 1, "missing") } }));
        Assert.IsType<UnprocessableEntityObjectResult>(await maker.Propose(receipt.Id, command with { Lines = new[] { new QcLine(line.Id, 3, 2, 1, "duplicate", new[] { "A", "A" }) } }));
        Assert.IsType<OkObjectResult>(await maker.Propose(receipt.Id, command)); var proposal = await db.ReceiptCorrections.SingleAsync();
        Assert.Equal(2, await db.ReceiptSerials.CountAsync(x => x.IsActive));
        Assert.IsType<ForbidResult>(await maker.Review(proposal.Id, "approve", new CorrectionReview(1, "self")));
        Assert.IsType<OkObjectResult>(await checker.Review(proposal.Id, "approve", new CorrectionReview(1, "independent review")));
        var old = await db.ReceiptSerials.Where(x => x.ReceiptLineId == originalLine.Id).OrderBy(x => x.Value).ToListAsync();
        Assert.Equal(new[] { "A", "B" }, old.Select(x => x.Value)); Assert.All(old, x => Assert.False(x.IsActive));
        Assert.Equal(2, await db.SerialDeactivations.CountAsync(x => x.ReceiptCorrectionId == proposal.Id));
        var replacement = await db.Receipts.Include(x => x.Lines).SingleAsync(x => x.Id == proposal.ReplacementReceiptId);
        Assert.Equal(new[] { "A", "C" }, await db.ReceiptSerials.Where(x => x.IsActive).OrderBy(x => x.Value).Select(x => x.Value).ToArrayAsync());
        Assert.Equal(2m, originalLine.AcceptedQuantity); Assert.True(originalLine.Superseded); Assert.Equal(2m, replacement.Lines.Single().EligibleAcceptedQuantity);
        var disposition = await db.SerialDeactivations.FirstAsync(); db.Entry(disposition).Property(x => x.EvidenceReference).CurrentValue = "overwrite";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Correction_carries_return_caps_and_cannot_reactivate_returned_serial_through_a_later_correction()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var (order, line, receipt) = await Seed(db, 3, 1, "A", "B", "C"); var originalLine = receipt.Lines.Single();
        var claims = new VendorClaimsController(db, new Actor("maker"));
        Assert.IsType<OkObjectResult>(await claims.ProposeReturn(new ReturnCommand(originalLine.Id, order.Version, 1, "RETURN", "proposal")));
        var returned = await db.SupplierReturns.SingleAsync();
        Assert.IsType<OkObjectResult>(await claims.CompleteReturn(returned.Id, new ReturnCompletion(returned.Version, order.Version, 1, 0, "handover A", new[] { "A" })));
        var maker = new ReceiptCorrectionsController(db, new Actor("maker")); var checker = new ReceiptCorrectionsController(db, new Actor("checker"));
        var command = new CorrectionCommand(order.Version, "C1", "C1", "reinspect remaining", "proof", new[] { new QcLine(line.Id, 4, 2, 2, "new QC", new[] { "B" }) });
        Assert.IsType<ConflictObjectResult>(await maker.Propose(receipt.Id, command with { Lines = new[] { new QcLine(line.Id, 4, 2, 2, "invalid returned", new[] { "A" }) } }));
        Assert.IsType<OkObjectResult>(await maker.Propose(receipt.Id, command)); var proposal = await db.ReceiptCorrections.SingleAsync();
        Assert.IsType<OkObjectResult>(await checker.Review(proposal.Id, "approve", new CorrectionReview(1, "review")));
        var replacement = await db.Receipts.Include(x => x.Lines).SingleAsync(x => x.Id == proposal.ReplacementReceiptId); var active = replacement.Lines.Single();
        Assert.Equal(1m, active.ReturnedAcceptedQuantity); Assert.Equal(1m, active.EligibleAcceptedQuantity); Assert.Equal(2m, line.OpenQuantity);
        Assert.IsType<ConflictObjectResult>(await maker.Propose(replacement.Id, command with { ExpectedOrderVersion = order.Version, GrnId = "C2", QcId = "C2", Lines = new[] { new QcLine(line.Id, 4, 2, 2, "invalid ancestor return", new[] { "A" }) } }));
        Assert.IsType<ConflictObjectResult>(await claims.ProposeReturn(new ReturnCommand(active.Id, order.Version, 4, "OVER", "over cap")));
        Assert.IsType<OkObjectResult>(await claims.ProposeReturn(new ReturnCommand(active.Id, order.Version, 3, "RETURN", "remaining")));
        var secondReturn = await db.SupplierReturns.SingleAsync(x => x.ReceiptLineId == active.Id);
        Assert.IsType<OkObjectResult>(await claims.CompleteReturn(secondReturn.Id, new ReturnCompletion(secondReturn.Version, order.Version, 1, 2, "remaining handover", new[] { "B" })));
        Assert.Equal(0m, active.EligibleAcceptedQuantity); Assert.Equal(2m, active.ReturnedAcceptedQuantity); Assert.Equal(2m, active.ReturnedRejectedQuantity);
        Assert.IsType<ConflictObjectResult>(await claims.ProposeReturn(new ReturnCommand(active.Id, order.Version, 1, "OVER", "again")));
        Assert.Equal(3m, originalLine.AcceptedQuantity); Assert.Equal(1m, originalLine.ReturnedAcceptedQuantity);
    }

    [Fact]
    public async Task Migration_preserves_old_serials_as_active_and_does_not_rewrite_values()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.GetService<IMigrator>().MigrateAsync(db.Database.GetMigrations().Single(x => x.EndsWith("_VendorDefectMappingEvidence")));
        var (order, line, receipt) = await Seed(db, 1, 0); var serialId = Guid.NewGuid(); var receiptLineId = receipt.Lines.Single().Id;
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ReceiptSerials (Id, ReceiptLineId, LegalEntityId, SkuId, Value) VALUES ({serialId}, {receiptLineId}, {"LE"}, {"SKU"}, {"LEGACY"})");
        await db.Database.MigrateAsync(); db.ChangeTracker.Clear();
        var serial = await db.ReceiptSerials.SingleAsync(); Assert.True(serial.IsActive); Assert.Equal("LEGACY", serial.Value); Assert.Equal(serialId, serial.Id); Assert.Equal(receiptLineId, serial.ReceiptLineId);
        Assert.Empty(await db.SerialDeactivations.ToListAsync());
    }

    [Fact]
    public async Task Cancelling_unperformed_return_unblocks_correction_without_releasing_serial_or_quantity()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var (order, line, receipt) = await Seed(db, 1, 0, "A");
        var claims = new VendorClaimsController(db, new Actor("maker"));
        Assert.IsType<OkObjectResult>(await claims.ProposeReturn(new ReturnCommand(receipt.Lines.Single().Id, order.Version, 1, "RETURN", "proposal")));
        var item = await db.SupplierReturns.SingleAsync();
        var corrections = new ReceiptCorrectionsController(db, new Actor("maker"));
        CorrectionCommand Command() => new(order.Version, "C1", "C1", "reinspect", "proof", new[] { new QcLine(line.Id, 1, 1, 0, "reinspection", new[] { "A" }) });
        Assert.IsType<ConflictObjectResult>(await corrections.Propose(receipt.Id, Command()));
        Assert.IsType<ConflictObjectResult>(await claims.CancelReturn(item.Id, new ReturnCancellation(99, order.Version, "cancel", "proof")));
        Assert.IsType<OkObjectResult>(await claims.CancelReturn(item.Id, new ReturnCancellation(item.Version, order.Version, "QC correction first", "cancel proof")));
        Assert.True((await db.ReceiptSerials.SingleAsync()).IsActive); Assert.Empty(await db.SerialDeactivations.ToListAsync()); Assert.Equal(0m, line.ReturnedAcceptedQuantity);
        Assert.IsType<ConflictObjectResult>(await claims.CompleteReturn(item.Id, new ReturnCompletion(item.Version, order.Version, 1, 0, "late", new[] { "A" })));
        Assert.IsType<OkObjectResult>(await corrections.Propose(receipt.Id, Command()));
    }

    [Fact]
    public async Task Independent_receipt_writers_cannot_activate_the_same_serial_twice()
    {
        var database = Path.Combine(Path.GetTempPath(), $"serial-race-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite($"Data Source={database};Default Timeout=10").Options;
        PurchaseOrder Order(string code)
        {
            var order = new PurchaseOrder { LegalEntityId = "LE", Code = code, WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued };
            order.Lines.Add(new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 1, UnitPriceMinor = 10, SerialRequired = true }); return order;
        }
        var first = Order("FIRST"); var second = Order("SECOND");
        await using (var seed = new ProcurementDbContext(options)) { await seed.Database.MigrateAsync(); seed.PurchaseOrders.AddRange(first, second); await seed.SaveChangesAsync(); }
        using var ready = new CountdownEvent(2); var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<IActionResult> Receive(PurchaseOrder order)
        {
            await using var db = new ProcurementDbContext(options); await db.Database.OpenConnectionAsync(); ready.Signal(); await start.Task;
            return await new ReceiptsController(db, new Actor("qc")).Confirm(new QcCommand("LE", order.Code, "QC", order.Id, new[] { new QcLine(order.Lines.Single().Id, 1, 1, 0, "inspection", new[] { "SAME-SERIAL" }) }));
        }
        var one = Task.Run(() => Receive(first)); var two = Task.Run(() => Receive(second));
        Assert.True(ready.Wait(TimeSpan.FromSeconds(10))); start.SetResult(); var results = await Task.WhenAll(one, two);
        Assert.Single(results.OfType<OkObjectResult>()); Assert.Single(results.OfType<ConflictObjectResult>());
        await using var verify = new ProcurementDbContext(options); Assert.Equal(1, await verify.ReceiptSerials.CountAsync(x => x.IsActive)); Assert.Equal(1, await verify.Receipts.CountAsync());
        Assert.Equal(1m, (await verify.PurchaseOrderLines.ToListAsync()).Sum(x => x.AcceptedQuantity));
    }

    private static async Task<(PurchaseOrder, PurchaseOrderLine, Receipt)> Seed(ProcurementDbContext db, int accepted, int rejected, params string[] serials)
    {
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Open };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = accepted, AcceptedQuantity = accepted, RejectedQuantity = rejected, UnitPriceMinor = 10, SerialRequired = true }; order.Lines.Add(line);
        var receipt = new Receipt { LegalEntityId = "LE", PurchaseOrderId = order.Id, GrnId = "ORIGINAL", QcId = "QC", Status = ReceiptStatus.QcConfirmed };
        var receiptLine = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = line.Id, CountedQuantity = accepted + rejected, AcceptedQuantity = accepted, RejectedQuantity = rejected, EvidenceReference = "original inspection" }; receipt.Lines.Add(receiptLine);
        db.PurchaseOrders.Add(order); db.Receipts.Add(receipt);
        foreach (var value in serials) db.ReceiptSerials.Add(new ReceiptSerial { ReceiptLineId = receiptLine.Id, LegalEntityId = "LE", SkuId = "SKU", Value = value });
        await db.SaveChangesAsync(); return (order, line, receipt);
    }
    private sealed class Actor(string name) : ICurrentActor
    {
        public string UserId => name;
        public IReadOnlySet<string> Roles => new HashSet<string> { "WarehouseQc", "Buyer", "Approver" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string value) { if (!LegalEntities.Contains(value)) throw new UnauthorizedAccessException(); }
    }
}
