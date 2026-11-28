using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Procurement.Api.Controllers;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class WarehouseScopeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> factory;
    public WarehouseScopeTests(WebApplicationFactory<Program> root)
    {
        var settings = new Dictionary<string, string?> { ["ConnectionStrings:ProcurementDb"] = $"Data Source={Path.Combine(Path.GetTempPath(), $"warehouse-scope-{Guid.NewGuid():N}.db")}" };
        foreach (var user in new[] { "reader", "empty" })
        {
            settings[$"DevelopmentAccounts:{user}:Password"] = "warehouse-test-only"; settings[$"DevelopmentAccounts:{user}:LegalEntities:0"] = "LE";
            var roles = new[] { "Buyer", "Ap", "WarehouseQc", "Approver", "Admin", "Requester" };
            for (var i = 0; i < roles.Length; i++) settings[$"DevelopmentAccounts:{user}:Roles:{i}"] = roles[i];
        }
        settings["DevelopmentAccounts:reader:Warehouses:0"] = "A";
        factory = root.WithWebHostBuilder(builder => { builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development"); builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings)); });
    }

    [Fact]
    public async Task Lists_details_reports_and_server_grants_do_not_expose_other_warehouse()
    {
        using var client = await Login("reader"); var (a, b) = await Seed();
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me"); Assert.Equal("A", me.GetProperty("warehouses")[0].GetString()); Assert.Equal(1, me.GetProperty("warehouses").GetArrayLength());
        var orders = await client.GetFromJsonAsync<JsonElement>("/api/procurement/orders?legalEntityId=LE"); Assert.Equal(1, orders.GetProperty("total").GetInt32()); Assert.Equal("PO-A", orders.GetProperty("items")[0].GetProperty("code").GetString());
        var receipts = await client.GetFromJsonAsync<JsonElement>("/api/procurement/receipts?legalEntityId=LE"); Assert.Equal(1, receipts.GetProperty("total").GetInt32());
        foreach (var path in new[] { "invoices", "claims", "supplier-returns", "sources", "exceptions" })
        {
            var result = await client.GetFromJsonAsync<JsonElement>($"/api/procurement/{path}?legalEntityId=LE"); Assert.True(result.GetArrayLength() == 1, $"{path}: expected one visible row, got {result.GetArrayLength()}");
        }
        foreach (var path in new[] { $"orders/{b.Order}", $"receipts/{b.Receipt}", $"invoices/{b.Invoice}", $"invoices/{b.Invoice}/matching-preview", $"invoices/{b.Invoice}/assessments", $"orders/{b.Order}/advances", $"orders/{b.Order}/amendments", $"orders/{b.Order}/cancellations", $"receipts/{b.Receipt}/corrections", $"exceptions/{b.Exception}", $"sources/{b.Authority}/switch-proposals", $"sources/{b.Authority}/drain-status" }) Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/procurement/" + path)).StatusCode);
        (await client.GetAsync($"/api/procurement/orders/{a.Order}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/procurement/reports/export?legalEntityId=LE&warehouseId=B")).StatusCode);
        var csv = await client.GetStringAsync("/api/procurement/reports/export?legalEntityId=LE"); Assert.Contains("PO-A", csv); Assert.DoesNotContain("PO-B", csv);
        var summary = await client.GetFromJsonAsync<JsonElement>("/api/procurement/reports/summary?legalEntityId=LE"); Assert.Equal(1, summary.GetProperty("totalOrders").GetInt32()); Assert.Equal(1, summary.GetProperty("openExceptions").GetInt32());
        using var empty = await Login("empty");
        Assert.Equal(0, (await empty.GetFromJsonAsync<JsonElement>("/api/procurement/orders?legalEntityId=LE")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await empty.GetAsync($"/api/procurement/orders/{a.Order}")).StatusCode);
    }

    [Fact]
    public async Task Hidden_warehouse_commands_have_no_effect_even_with_all_business_roles()
    {
        using var client = await Login("reader"); var (_, b) = await Seed();
        var writes = new (string Path, object Body)[]
        {
            ($"orders/{b.Order}/issue", new { expectedVersion = 1 }),
            ($"orders/{b.Order}/close", new { expectedVersion = 1, reason = "close", evidenceReference = "proof" }),
            ($"orders/{b.Order}/advances", new { expectedOrderVersion = 1, amountMinor = "1", reason = "advance", evidenceReference = "proof" }),
            ($"invoices/{b.Invoice}/assess", new { expectedVersion = 1, evidenceReference = "proof" }),
            ($"claims/{b.Claim}/eta", new { expectedVersion = 1, supplierEtaUtc = DateTimeOffset.UtcNow.AddDays(2), evidenceReference = "proof" }),
            ($"supplier-returns/{b.Return}/complete", new { expectedVersion = 1, expectedOrderVersion = 1, acceptedQuantity = "1", rejectedQuantity = "0", evidenceReference = "proof" }),
            ($"supplier-returns/{b.Return}/cancel", new { expectedVersion = 1, expectedOrderVersion = 1, reason = "cancel", evidenceReference = "proof" }),
            ("claims", new { purchaseOrderLineId = b.Line, expectedOrderVersion = 1, reasonCode = "DEFECT", evidenceReference = "proof" }),
            ("receipts/qc-confirm", new { legalEntityId = "LE", grnId = "SPOOF", qcId = "QC", purchaseOrderId = b.Order, lines = new[] { new { purchaseOrderLineId = b.Line, counted = "1", accepted = "1", rejected = "0", evidenceReference = "proof" } } }),
            ("supplier-returns", new { receiptLineId = b.ReceiptLine, expectedOrderVersion = 1, quantity = "1", reasonCode = "RETURN", evidenceReference = "proof" })
        };
        foreach (var (path, body) in writes) Assert.Equal(HttpStatusCode.NotFound, (await Write(client, path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Write(client, "orders", new { legalEntityId = "LE", code = "SPOOF", supplierId = Guid.NewGuid(), warehouseId = "B", currency = "VND", lines = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Write(client, "exceptions", new { legalEntityId = "LE", referenceId = b.Order.ToString(), reasonCode = "SPOOF", owner = "reader", evidence = "proof" })).StatusCode);
        using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>(); Assert.Equal(1, (await db.PurchaseOrders.SingleAsync(x => x.Id == b.Order)).Version); Assert.Equal(2, await db.Receipts.CountAsync()); Assert.Empty(await db.PurchaseAdvances.ToListAsync());
    }

    [Fact]
    public async Task Import_metadata_rows_error_files_and_commit_recheck_warehouse_permission()
    {
        using var client = await Login("reader"); var (_, b) = await Seed(); Guid batchId; string checksum;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var batch = new ImportBatch { LegalEntityId = "LE", Checksum = "hidden-checksum", Status = "Previewed", OriginalSource = "private source" }; batchId = batch.Id; checksum = batch.Checksum;
            var raw = JsonSerializer.Serialize(new QcCommand("LE", "HIDDEN-IMPORT", "QC", b.Order, new[] { new QcLine(b.Line, 1, 1, 0, "private evidence") }), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            db.ImportBatches.Add(batch); db.ImportEvidence.Add(new ImportEvidence { ImportBatchId = batch.Id, RowNumber = 1, ExternalId = "hidden", Kind = "Receipt", Raw = raw, Hash = "hash", Status = "Accepted" }); await db.SaveChangesAsync();
        }
        foreach (var suffix in new[] { "", "/rows", "/error-file" }) Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/procurement/imports/{batchId}{suffix}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Write(client, $"imports/{batchId}/commit", new { expectedVersion = 1, checksum })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Write(client, $"imports/{batchId}/revalidate", new { expectedVersion = 1, evidenceReference = "proof" })).StatusCode);
        using var scopeVerify = factory.Services.CreateScope(); Assert.Equal("Previewed", (await scopeVerify.ServiceProvider.GetRequiredService<ProcurementDbContext>().ImportBatches.SingleAsync()).Status);
    }

    [Fact]
    public async Task Pr_quantity_cap_includes_orders_in_warehouses_hidden_from_current_user()
    {
        using var client = await Login("reader"); var (_, b) = await Seed(); Guid supplierId, sourceId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var supplier = new Supplier { LegalEntityId = "LE", Code = "SUP", Name = "Supplier", CountryCode = "VN", TaxIdentity = "TAX", Status = SupplierStatus.Verified }; supplierId = supplier.Id; db.Suppliers.Add(supplier);
            var request = new PurchaseRequest { LegalEntityId = "LE", Code = "PR", CostCenter = "CC", Currency = "VND", CreatedBy = "requester", Status = RequestStatus.Approved };
            var source = new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 10 }; sourceId = source.Id; request.Lines.Add(source); db.PurchaseRequests.Add(request);
            db.PurchaseOrderLines.Add(new PurchaseOrderLine { PurchaseOrderId = b.Order, PurchaseRequestLineId = source.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 60, UnitPriceMinor = 10 }); await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, "orders", new { legalEntityId = "LE", code = "OVER", supplierId, warehouseId = "A", currency = "VND", lines = new[] { new { skuId = "SKU", uom = "EA", quantity = "60", unitPriceMinor = "10", purchaseRequestLineId = sourceId } } })).StatusCode);
        using var verify = factory.Services.CreateScope(); Assert.Equal(2, await verify.ServiceProvider.GetRequiredService<ProcurementDbContext>().PurchaseOrders.CountAsync());
    }

    private sealed record SeedIds(Guid Order, Guid Line, Guid Receipt, Guid ReceiptLine, Guid Invoice, Guid Claim, Guid Return, Guid Exception, Guid Authority);
    private async Task<(SeedIds, SeedIds)> Seed()
    {
        using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>(); var result = new List<SeedIds>();
        foreach (var warehouse in new[] { "A", "B" })
        {
            var order = new PurchaseOrder { LegalEntityId = "LE", Code = "PO-" + warehouse, WarehouseId = warehouse, Currency = "VND", Status = OrderStatus.PartiallyReceived };
            var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 10, AcceptedQuantity = 5, UnitPriceMinor = 10 }; order.Lines.Add(line); db.PurchaseOrders.Add(order);
            var receipt = new Receipt { LegalEntityId = "LE", PurchaseOrderId = order.Id, GrnId = "GRN-" + warehouse, QcId = "QC", Status = ReceiptStatus.QcConfirmed };
            var receiptLine = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = line.Id, CountedQuantity = 5, AcceptedQuantity = 5, EvidenceReference = "proof" }; receipt.Lines.Add(receiptLine); db.Receipts.Add(receipt);
            var invoice = new SupplierInvoice { LegalEntityId = "LE", PurchaseOrderId = order.Id, InvoiceNumber = "INV-" + warehouse, Currency = "VND", EvidenceReference = "proof" }; invoice.Lines.Add(new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = line.Id, Quantity = 1, UnitPriceMinor = 10 }); db.SupplierInvoices.Add(invoice);
            var claim = new ReplacementClaim { LegalEntityId = "LE", PurchaseOrderLineId = line.Id, ReasonCode = "SHORT", EvidenceReference = "proof", CreatedBy = "owner" }; db.ReplacementClaims.Add(claim);
            var returned = new SupplierReturn { LegalEntityId = "LE", ReceiptLineId = receiptLine.Id, Quantity = 1, ReasonCode = "RETURN", EvidenceReference = "proof", CreatedBy = "owner" }; db.SupplierReturns.Add(returned);
            var exception = new ExceptionCase { LegalEntityId = "LE", ReferenceId = order.Id.ToString(), ReasonCode = "REVIEW", Owner = "reader" }; db.ExceptionCases.Add(exception);
            var authority = new SourceAuthority { LegalEntityId = "LE", WarehouseId = warehouse, Mode = "Standalone", Writer = "Procurement", Checkpoint = "initial" }; db.SourceAuthorities.Add(authority);
            result.Add(new SeedIds(order.Id, line.Id, receipt.Id, receiptLine.Id, invoice.Id, claim.Id, returned.Id, exception.Id, authority.Id));
        }
        await db.SaveChangesAsync(); return (result[0], result[1]);
    }
    private async Task<HttpClient> Login(string userId)
    {
        var client = factory.CreateClient(new() { HandleCookies = true }); await Csrf(client);
        (await client.PostAsJsonAsync("/api/auth/development-login", new { userId, password = "warehouse-test-only", warehouses = new[] { "*" } })).EnsureSuccessStatusCode(); await Csrf(client); return client;
    }
    private static async Task Csrf(HttpClient client) { var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf"); client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString()); }
    private static Task<HttpResponseMessage> Write(HttpClient client, string path, object body) { client.DefaultRequestHeaders.Remove("Idempotency-Key"); client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString()); return client.PostAsJsonAsync("/api/procurement/" + path, body); }
}
