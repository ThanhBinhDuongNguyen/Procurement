using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class MatchingToleranceTests
{
    [Fact]
    public async Task Approved_currency_policy_uses_unit_and_total_caps_without_weakening_quantity_or_snapshot_history()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options); await db.Database.MigrateAsync();
        var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Open };
        var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 2, AcceptedQuantity = 2, UnitPriceMinor = 100 }; order.Lines.Add(line); db.PurchaseOrders.Add(order);
        var receipt = new Receipt { LegalEntityId = "LE", GrnId = "GRN", QcId = "QC", PurchaseOrderId = order.Id, Status = ReceiptStatus.QcConfirmed }; var receiptLine = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = line.Id, CountedQuantity = 2, AcceptedQuantity = 2 }; receipt.Lines.Add(receiptLine); db.Receipts.Add(receipt);
        var invoice = new SupplierInvoice { LegalEntityId = "LE", PurchaseOrderId = order.Id, InvoiceNumber = "INV", Currency = "VND", EvidenceReference = "scan" }; var invoiceLine = new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = line.Id, Quantity = 2, UnitPriceMinor = 102 }; invoice.Lines.Add(invoiceLine); db.SupplierInvoices.Add(invoice);
        db.ReceiptInvoiceAllocations.Add(new ReceiptInvoiceAllocation { ReceiptLineId = receiptLine.Id, SupplierInvoiceLineId = invoiceLine.Id, Quantity = 2 }); await db.SaveChangesAsync();
        var actor = new Actor(); var policies = new MatchingPoliciesController(db, actor); var invoices = new InvoicesController(db, actor);
        async Task<JsonElement> Preview() => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await invoices.Preview(invoice.Id)).Value);
        Assert.Equal("HOLD", (await Preview()).GetProperty("status").GetString());
        Assert.IsType<OkObjectResult>(await policies.Approve(new ToleranceCommand("LE", "USD", 0, 200, 4, "USD only")));
        Assert.Equal("HOLD", (await Preview()).GetProperty("status").GetString());
        Assert.IsType<OkObjectResult>(await policies.Approve(new ToleranceCommand("LE", "VND", 0, 200, 3, "total cap 3")));
        Assert.Equal("HOLD", (await Preview()).GetProperty("status").GetString());
        Assert.IsType<ConflictObjectResult>(await policies.Approve(new ToleranceCommand("LE", "VND", 0, 200, 4, "stale")));
        Assert.IsType<OkObjectResult>(await policies.Approve(new ToleranceCommand("LE", "VND", 1, 200, 4, "approved cap 4")));
        var preview = await Preview(); Assert.Equal("MATCHED", preview.GetProperty("status").GetString()); Assert.Equal(2, preview.GetProperty("policyVersion").GetInt32());
        Assert.IsType<OkObjectResult>(await invoices.Assess(invoice.Id, new MatchingAssessment(1, "assessment")));
        var assessment = await db.MatchCases.SingleAsync(); var snapshot = assessment.SnapshotJson; Assert.Contains("policyVersion", snapshot);
        Assert.IsType<OkObjectResult>(await policies.Approve(new ToleranceCommand("LE", "VND", 2, 0, 0, "strict revision")));
        Assert.Equal("HOLD", (await Preview()).GetProperty("status").GetString()); Assert.Equal(snapshot, assessment.SnapshotJson);
        Assert.IsType<OkObjectResult>(await policies.Approve(new ToleranceCommand("LE", "VND", 3, 200, 4, "restore approved cap")));
        receiptLine.ReturnedAcceptedQuantity = 1; await db.SaveChangesAsync();
        Assert.Equal("HOLD", (await Preview()).GetProperty("status").GetString());
        Assert.Empty(await db.FinanceMatchProjections.ToListAsync());
        var policy = await db.MatchingTolerancePolicies.SingleAsync(x => x.Currency == "VND" && x.PolicyVersion == 2); db.Entry(policy).Property(x => x.EvidenceReference).CurrentValue = "rewrite"; await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
    private sealed class Actor : ICurrentActor
    {
        public string UserId => "checker";
        public IReadOnlySet<string> Roles => new HashSet<string> { "Ap", "Approver" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string entity) { if (!LegalEntities.Contains(entity)) throw new UnauthorizedAccessException(); }
    }
}
