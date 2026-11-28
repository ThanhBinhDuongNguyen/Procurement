using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class VendorDefectMappingTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> factory;
    public VendorDefectMappingTests(WebApplicationFactory<Program> root)
    {
        var database = Path.Combine(Path.GetTempPath(), $"vendor-mapping-{Guid.NewGuid():N}.db");
        factory = root.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:ProcurementDb"] = $"Data Source={database}",
                ["IntegrationClients:wms:Token"] = "mapping-wms-test", ["IntegrationClients:wms:Source"] = "WMS", ["IntegrationClients:wms:LegalEntities:0"] = "LE", ["IntegrationClients:wms:Warehouses:0"] = "WH",
                ["IntegrationClients:other:Token"] = "mapping-other-test", ["IntegrationClients:other:Source"] = "WMS", ["IntegrationClients:other:LegalEntities:0"] = "LE", ["IntegrationClients:other:Warehouses:0"] = "WH",
                ["IntegrationClients:fin:Token"] = "mapping-fin-test", ["IntegrationClients:fin:Source"] = "FIN", ["IntegrationClients:fin:LegalEntities:0"] = "LE",
                ["DevelopmentAccounts:reviewer:Password"] = "mapping-review-test", ["DevelopmentAccounts:reviewer:Roles:0"] = "Approver", ["DevelopmentAccounts:reviewer:LegalEntities:0"] = "LE", ["DevelopmentAccounts:reviewer:Warehouses:0"] = "*",
                ["DevelopmentAccounts:buyer:Password"] = "mapping-buyer-test", ["DevelopmentAccounts:buyer:Roles:0"] = "Buyer", ["DevelopmentAccounts:buyer:LegalEntities:0"] = "LE", ["DevelopmentAccounts:buyer:Warehouses:0"] = "*"
            }));
        });
    }

    [Fact]
    public async Task Mapping_preserves_original_requires_source_scope_and_credit_evidence_before_close()
    {
        using var wms = Connector("mapping-wms-test"); using var other = Connector("mapping-other-test"); using var fin = Connector("mapping-fin-test");
        Guid lineId, wrongWarehouseLineId, orderId, invoiceId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var supplier = new Supplier { LegalEntityId = "LE", Code = "SUP", Name = "Supplier", CountryCode = "VN", TaxIdentity = "TAX" }; db.Suppliers.Add(supplier);
            var order = new PurchaseOrder { LegalEntityId = "LE", Code = "MAPPED", WarehouseId = "WH", SupplierId = supplier.Id, Currency = "VND", Status = OrderStatus.Closed }; orderId = order.Id;
            var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 2, AcceptedQuantity = 2, UnitPriceMinor = 10 }; order.Lines.Add(line); lineId = line.Id; db.PurchaseOrders.Add(order);
            var hidden = new PurchaseOrder { LegalEntityId = "LE", Code = "HIDDEN", WarehouseId = "OTHER", SupplierId = supplier.Id, Currency = "VND", Status = OrderStatus.Open };
            var hiddenLine = new PurchaseOrderLine { PurchaseOrderId = hidden.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 2, AcceptedQuantity = 2, UnitPriceMinor = 10 }; hidden.Lines.Add(hiddenLine); wrongWarehouseLineId = hiddenLine.Id; db.PurchaseOrders.Add(hidden);
            var invoice = new SupplierInvoice { LegalEntityId = "LE", SupplierId = supplier.Id, PurchaseOrderId = order.Id, InvoiceNumber = "INV", Currency = "VND", EvidenceReference = "invoice" }; invoiceId = invoice.Id;
            invoice.Lines.Add(new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = line.Id, Quantity = 2, UnitPriceMinor = 10 }); db.SupplierInvoices.Add(invoice);
            db.FinanceMatchProjections.Add(new FinanceMatchProjection { LegalEntityId = "LE", MatchId = "MATCH", MatchVersion = 1, SupplierInvoiceId = invoice.Id, Status = "MATCHED", PayloadJson = "{}" });
            db.SourceAuthorities.Add(new SourceAuthority { LegalEntityId = "LE", WarehouseId = "WH", Mode = "Connected", Writer = "WMS", Checkpoint = "initial" }); await db.SaveChangesAsync();
        }
        var original = Event("RMA", "2");
        var received = await wms.PostAsJsonAsync("/internal/contracts/H09/events", original); received.EnsureSuccessStatusCode();
        var ack = await received.Content.ReadFromJsonAsync<JsonElement>(); var caseId = ack.GetProperty("data").GetProperty("caseId").GetGuid();
        var path = $"/internal/contracts/H09/cases/{caseId}/mapping";
        var mapping = new { expectedOrderVersion = 1, purchaseOrderLineId = lineId, vendorId = "SUP", evidenceReference = "wms-original-line-mapping" };
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(path, mapping)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fin.PostAsJsonAsync(path, mapping)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wms.PostAsJsonAsync(path, mapping with { purchaseOrderLineId = wrongWarehouseLineId })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await wms.PostAsJsonAsync(path, mapping with { expectedOrderVersion = 99 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await wms.PostAsJsonAsync(path, mapping with { vendorId = "WRONG" })).StatusCode);
        var first = await wms.PostAsJsonAsync(path, mapping); first.EnsureSuccessStatusCode();
        var replay = await wms.PostAsJsonAsync(path, mapping); replay.EnsureSuccessStatusCode(); Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        using (var restricted = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["IntegrationClients:wms:Warehouses:0"] = "REVOKED" }))))
        using (var revoked = restricted.CreateClient())
        {
            revoked.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "mapping-wms-test");
            Assert.Equal(HttpStatusCode.Forbidden, (await revoked.PostAsJsonAsync(path, mapping)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await wms.PostAsJsonAsync(path, mapping with { evidenceReference = "changed" })).StatusCode);
        Assert.Equal(await received.Content.ReadAsStringAsync(), await (await wms.PostAsJsonAsync("/internal/contracts/H09/events", original)).Content.ReadAsStringAsync());
        var second = await wms.PostAsJsonAsync("/internal/contracts/H09/events", Event("RMA2", "1")); second.EnsureSuccessStatusCode();
        var secondId = (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("caseId").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await wms.PostAsJsonAsync($"/internal/contracts/H09/cases/{secondId}/mapping", mapping with { expectedOrderVersion = 2 })).StatusCode);
        using var buyer = await Login("buyer", "mapping-buyer-test");
        var rows = await buyer.GetFromJsonAsync<JsonElement>("/api/procurement/vendor-defects?legalEntityId=LE");
        Assert.Equal("OpenVendorClaim", rows.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == caseId).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync("/api/procurement/vendor-defects?legalEntityId=HIDDEN")).StatusCode);
        var excess = System.Text.Json.Nodes.JsonNode.Parse(Event("RMA3", "1").GetRawText())!;
        excess["data"]!["poLineId"] = lineId.ToString(); excess["data"]!["vendorId"] = "SUP";
        Assert.Equal(HttpStatusCode.Conflict, (await wms.PostAsJsonAsync("/internal/contracts/H09/events", excess)).StatusCode);
        var close = new { expectedVersion = 2, reason = "complete", evidenceReference = "closure-review" };
        Assert.Equal(HttpStatusCode.Conflict, (await Write(buyer, $"/api/procurement/orders/{orderId}/close", close)).StatusCode);
        (await fin.PostAsJsonAsync("/internal/finance/payable-evidence", new { legalEntityId = "LE", payableId = "PAY", invoiceId, currency = "VND", openMinor = 20, sourceVersion = 1, evidenceReference = "fin-payable" })).EnsureSuccessStatusCode();
        (await fin.PostAsJsonAsync("/internal/contracts/H11/events", Credit("CREDIT1", "APPROVED", caseId))).EnsureSuccessStatusCode();
        (await fin.PostAsJsonAsync("/internal/contracts/H11/events", Credit("CREDIT1", "APPLIED", caseId))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(buyer, $"/api/procurement/orders/{orderId}/close", close)).StatusCode);
        (await fin.PostAsJsonAsync("/internal/contracts/H11/events", Credit("CREDIT2", "APPROVED", caseId))).EnsureSuccessStatusCode();
        (await fin.PostAsJsonAsync("/internal/contracts/H11/events", Credit("CREDIT2", "APPLIED", caseId))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await fin.PostAsJsonAsync("/internal/contracts/H11/events", Credit("CREDIT3", "APPLIED", caseId))).StatusCode);
        // Financial settlement does not replace independent review of the mapping exception.
        Assert.Equal(HttpStatusCode.Conflict, (await Write(buyer, $"/api/procurement/orders/{orderId}/close", close)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var item = await db.VendorDefectCases.SingleAsync(x => x.Id == caseId);
            Assert.Equal("WaitingEvidence", item.Status); Assert.Null(item.PurchaseOrderLineId); Assert.Equal(original.GetRawText(), item.PayloadJson);
            Assert.Equal(1, await db.VendorDefectMappings.CountAsync());
            var exception = await db.ExceptionCases.SingleAsync(x => x.ReferenceId == caseId.ToString()); Assert.Equal(ExceptionStatus.PendingClosure, exception.Status);
            using var reviewer = await Login("reviewer", "mapping-review-test");
            (await Write(reviewer, $"/api/procurement/exceptions/{exception.Id}/approve-closure", new { expectedVersion = exception.Version, evidence = "independent mapping review", verifiedOutcome = true, outcomeReference = exception.VerifiedOutcomeReference })).EnsureSuccessStatusCode();
        }
        (await Write(buyer, $"/api/procurement/orders/{orderId}/close", close)).EnsureSuccessStatusCode();
        rows = await buyer.GetFromJsonAsync<JsonElement>("/api/procurement/vendor-defects?legalEntityId=LE");
        var resolved = rows.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == caseId);
        Assert.Equal("ResolvedByCredit", resolved.GetProperty("status").GetString()); Assert.Equal("20", resolved.GetProperty("appliedMinor").GetString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            Assert.Equal(OrderStatus.Closed, (await db.PurchaseOrders.SingleAsync(x => x.Id == orderId)).Status);
            var item = await db.VendorDefectCases.SingleAsync(x => x.Id == caseId); db.Entry(item).Property(x => x.PayloadJson).CurrentValue = "{}";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            db.Entry(item).State = EntityState.Unchanged;
            var storedMapping = await db.VendorDefectMappings.SingleAsync(); db.Entry(storedMapping).Property(x => x.EvidenceReference).CurrentValue = "changed";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Additive_mapping_migration_preserves_existing_H09_raw_evidence()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        var previous = db.Database.GetMigrations().Single(x => x.EndsWith("_ImportCorrectionChain"));
        await db.GetService<IMigrator>().MigrateAsync(previous);
        var item = new VendorDefectCase { LegalEntityId = "LE", RmaId = "LEGACY", QcId = "QC", Quantity = 1, Status = "WaitingEvidence", EvidenceReference = "original", PayloadJson = "{\"legacy\":true}", OccurredAtUtc = DateTimeOffset.Parse("2026-11-27T00:00:00Z") };
        db.VendorDefectCases.Add(item); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        await db.Database.MigrateAsync();
        var stored = await db.VendorDefectCases.SingleAsync();
        Assert.Equal(item.Id, stored.Id); Assert.Equal(item.PayloadJson, stored.PayloadJson); Assert.Equal(item.OccurredAtUtc, stored.OccurredAtUtc); Assert.Null(stored.PurchaseOrderLineId);
        Assert.Empty(await db.VendorDefectMappings.ToListAsync());
    }

    private HttpClient Connector(string token) { var client = factory.CreateClient(); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token); return client; }
    private async Task<HttpClient> Login(string userId, string password)
    {
        var client = factory.CreateClient(new() { HandleCookies = true }); await Csrf(client);
        (await client.PostAsJsonAsync("/api/auth/development-login", new { userId, password })).EnsureSuccessStatusCode(); await Csrf(client); return client;
    }
    private static async Task Csrf(HttpClient client)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf"); client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
    }
    private static Task<HttpResponseMessage> Write(HttpClient client, string path, object value) { client.DefaultRequestHeaders.Remove("Idempotency-Key"); client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString()); return client.PostAsJsonAsync(path, value); }
    private static JsonElement Event(string rma, string quantity) => JsonSerializer.SerializeToElement(new { messageId = rma, contractId = "H09", schemaVersion = 2, kind = "EVENT", source = "WMS", target = "PROC", legalEntityId = "LE", correlationId = rma, occurredAt = "2026-11-28T00:00:00Z", recordedAt = "2026-11-28T00:00:01Z", idempotencyKey = rma, data = new { rmaId = rma, qcId = "QC", grnId = "RETURN", orderLineId = "OMS-LINE", skuId = "SKU", qty = quantity, observedSerials = Array.Empty<string>(), disposition = "QUARANTINE", defectParty = "VENDOR", evidenceRef = "photos" } });
    private static JsonElement Credit(string memo, string status, Guid sourceCaseId) => JsonSerializer.SerializeToElement(new { messageId = memo + status, contractId = "H11", schemaVersion = 2, kind = "EVENT", source = "FIN", target = "PROC", legalEntityId = "LE", correlationId = memo, occurredAt = "2026-11-28T00:00:00Z", recordedAt = "2026-11-28T00:00:01Z", idempotencyKey = memo + status, data = new { legalEntityId = "LE", memoId = memo, vendorId = "SUP", payableId = "PAY", currency = "VND", amountMinor = 10, status, sourceCaseId = sourceCaseId.ToString(), approvalRef = "finance-approval" } });
}
