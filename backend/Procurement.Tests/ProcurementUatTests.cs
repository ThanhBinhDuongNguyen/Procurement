using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Procurement.Tests;

public sealed class ProcurementUatTests
{
    [Fact]
    public async Task HTTP_purchase_flow_persists_after_host_restart_and_enforces_scope_SoD_and_replay()
    {
        var path = Path.Combine(Path.GetTempPath(), $"procurement-uat-{Guid.NewGuid():N}.db");
        var settings = new Dictionary<string, string?> { ["ConnectionStrings:ProcurementDb"] = $"Data Source={path}", ["Outbox:Enabled"] = "false" };
        foreach (var (name, roles) in new[] { ("operator", new[] { "Buyer", "Requester", "WarehouseQc", "Ap", "Approver" }), ("reviewer", new[] { "Approver" }), ("admin", new[] { "Admin" }) })
        {
            settings[$"DevelopmentAccounts:{name}:Password"] = "uat-test-only";
            settings[$"DevelopmentAccounts:{name}:LegalEntities:0"] = "LE-01";
            settings[$"DevelopmentAccounts:{name}:Warehouses:0"] = "*";
            for (var i = 0; i < roles.Length; i++) settings[$"DevelopmentAccounts:{name}:Roles:{i}"] = roles[i];
        }
        WebApplicationFactory<Program> Host() => new WebApplicationFactory<Program>().WithWebHostBuilder(builder => { builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development"); builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings)); });
        Guid orderId, receiptId, invoiceId;
        using (var host = Host())
        {
            using var admin = await Login(host, "admin"); using var buyer = await Login(host, "operator"); using var reviewer = await Login(host, "reviewer");
            var skuPreview = await Write(admin, "/api/procurement/imports/sku-csv/preview", new { legalEntityId = "LE-01", csv = "legalEntityId,skuId,name,uom,serialRequired\nLE-01,SKU,UAT item,EA,false", quantityStep = "1" });
            Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/api/procurement/catalog?legalEntityId=LE-01")).GetArrayLength());
            await Write(admin, $"/api/procurement/imports/{Id(skuPreview)}/commit", new { expectedVersion = 1, checksum = skuPreview.GetProperty("checksum").GetString() });
            var needBy = DateTimeOffset.UtcNow.AddMonths(1);
            await Write(admin, "/api/procurement/policies/budgets", new { legalEntityId = "LE-01", costCenter = "OPS", currency = "VND", period = needBy.ToString("yyyy-MM"), limitMinor = 10000 });
            var supplier = await Write(buyer, "/api/procurement/suppliers", new { legalEntityId = "LE-01", code = "NCC-UAT", name = "UAT supplier", countryCode = "VN", taxIdentity = "UAT-TAX" });
            await Write(buyer, $"/api/procurement/suppliers/{Id(supplier)}/verify", new { expectedVersion = 1 });
            var request = await Write(buyer, "/api/procurement/requests", new { legalEntityId = "LE-01", code = "PR-UAT", costCenter = "OPS", currency = "VND", needByUtc = needBy, lines = new[] { new { skuId = "SKU", uom = "EA", quantity = 100, unitPriceMinor = 10 } } });
            var requestId = Id(request); await Write(buyer, $"/api/procurement/requests/{requestId}/submit", new { expectedVersion = 1 });
            await Write(buyer, $"/api/procurement/requests/{requestId}/approve", new { expectedVersion = 2, reason = "self" }, HttpStatusCode.Forbidden);
            await Write(reviewer, $"/api/procurement/requests/{requestId}/approve", new { expectedVersion = 2, reason = "Independent review" });
            var requestDetail = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/requests/{requestId}");
            var poPreview = await Write(buyer, "/api/procurement/imports/po-csv/preview", new { legalEntityId = "LE-01", csv = "legalEntityId,vendorId,poId,poVersion,poLineId,warehouseId,skuId,qty,unitPriceMinor,currency\nLE-01,NCC-UAT,PO-UAT,1,SOURCE-L1,WH,SKU,100,10,VND", paymentTerms = "DueOnReceipt", approvedRequestLines = new Dictionary<string, Guid> { ["SOURCE-L1"] = requestDetail.GetProperty("lines")[0].GetProperty("id").GetGuid() } });
            Assert.Equal(1, poPreview.GetProperty("accepted").GetInt32());
            await Write(buyer, $"/api/procurement/imports/{Id(poPreview)}/commit", new { expectedVersion = 1, checksum = poPreview.GetProperty("checksum").GetString() });
            var orderRows = await buyer.GetFromJsonAsync<JsonElement>("/api/procurement/orders?legalEntityId=LE-01"); orderId = orderRows.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("code").GetString() == "PO-UAT").GetProperty("id").GetGuid();
            await Write(buyer, $"/api/procurement/orders/{orderId}/issue", new { expectedVersion = 99 }, HttpStatusCode.Conflict);
            await Write(buyer, $"/api/procurement/orders/{orderId}/issue", new { expectedVersion = 1 });
            var detail = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/orders/{orderId}"); var poLine = detail.GetProperty("lines")[0].GetProperty("id").GetGuid();
            var qc = new { legalEntityId = "LE-01", grnId = "GRN-UAT", qcId = "QC-UAT", purchaseOrderId = orderId, lines = new[] { new { purchaseOrderLineId = poLine, counted = 98, accepted = 96, rejected = 2, evidenceReference = "uat-qc-evidence" } } };
            var receipt = await Write(buyer, "/api/procurement/receipts/qc-confirm", qc, key: "qc-stable"); receiptId = Id(receipt);
            var replay = await Write(buyer, "/api/procurement/receipts/qc-confirm", qc, key: "qc-stable"); Assert.Equal(receipt.GetRawText(), replay.GetRawText());
            await Write(buyer, "/api/procurement/receipts/qc-confirm", qc with { grnId = "CHANGED" }, HttpStatusCode.Conflict, "qc-stable");
            var receiptPreview = await Write(buyer, "/api/procurement/imports/receipt-csv/preview", new { legalEntityId = "LE-01", csv = "grnId,qcId,poId,poLineId,skuId,countedQty,acceptedQty,rejectedQty,evidenceRef\nGRN-UAT-2,QC-UAT-2,PO-UAT,SOURCE-L1,SKU,2,2,0,uat-replacement-evidence" });
            Assert.Equal(1, receiptPreview.GetProperty("accepted").GetInt32());
            await Write(buyer, $"/api/procurement/imports/{Id(receiptPreview)}/commit", new { expectedVersion = 1, checksum = receiptPreview.GetProperty("checksum").GetString() });
            detail = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/orders/{orderId}"); Assert.Equal("2", detail.GetProperty("lines")[0].GetProperty("openQuantity").GetString());
            var receiptDetail = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/receipts/{receiptId}");
            Assert.Equal("96", receiptDetail.GetProperty("lines")[0].GetProperty("acceptedQty").GetString());
            var invoice = await Write(buyer, "/api/procurement/invoices", new { legalEntityId = "LE-01", purchaseOrderId = orderId, invoiceNumber = "INV-UAT", evidenceReference = "invoice-evidence", lines = new[] { new { purchaseOrderLineId = poLine, quantity = 96, unitPriceMinor = 10 } } }); invoiceId = Id(invoice);
            var createdException = await Write(buyer, "/api/procurement/exceptions", new { legalEntityId = "LE-01", referenceId = orderId.ToString(), reasonCode = "SHORT", owner = "operator", evidence = "QC-UAT", dueAtUtc = DateTimeOffset.UtcNow.AddDays(1) });
            await Write(buyer, $"/api/procurement/exceptions/{Id(createdException)}/request-closure", new { expectedVersion = 1, evidence = "insufficient", verifiedOutcome = false }, HttpStatusCode.UnprocessableEntity);
            await Write(buyer, $"/api/procurement/exceptions/{Id(createdException)}/request-closure", new { expectedVersion = 1, evidence = "verified outcome", verifiedOutcome = true, outcomeReference = "OUTCOME" });
            var denied = await Write(buyer, $"/api/procurement/exceptions/{Id(createdException)}/approve-closure", new { expectedVersion = 2, evidence = "self review", verifiedOutcome = true, outcomeReference = "OUTCOME" }, HttpStatusCode.Forbidden);
            Assert.Equal(403, denied.GetProperty("status").GetInt32()); Assert.Equal("PERMISSION_DENIED", denied.GetProperty("code").GetString()); Assert.False(string.IsNullOrWhiteSpace(denied.GetProperty("correlationId").GetString()));
            await Write(reviewer, $"/api/procurement/exceptions/{Id(createdException)}/approve-closure", new { expectedVersion = 2, evidence = "independent review", verifiedOutcome = true, outcomeReference = "OUTCOME" });
            Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync("/api/procurement/receipts?legalEntityId=OTHER")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await buyer.GetAsync("/api/procurement/receipts?legalEntityId=LE-01&page=0")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await buyer.GetAsync($"/api/procurement/receipts/{Guid.NewGuid()}")).StatusCode);
        }
        using (var restarted = Host())
        {
            using var buyer = await Login(restarted, "operator");
            var order = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/orders/{orderId}"); Assert.Equal("98", order.GetProperty("lines")[0].GetProperty("acceptedQuantity").GetString());
            var receipt = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/receipts/{receiptId}"); Assert.Equal("GRN-UAT", receipt.GetProperty("grnId").GetString());
            var rows = await buyer.GetFromJsonAsync<JsonElement>("/api/procurement/receipts?legalEntityId=LE-01"); Assert.Equal(2, rows.GetProperty("total").GetInt32());
            var preview = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/invoices/{invoiceId}/matching-preview"); Assert.Equal("HOLD", preview.GetProperty("status").GetString());
        }
    }

    private static Guid Id(JsonElement value) => value.GetProperty("id").GetGuid();
    private static async Task<HttpClient> Login(WebApplicationFactory<Program> host, string user)
    {
        var client = host.CreateClient(new() { HandleCookies = true });
        await Csrf(client); (await client.PostAsJsonAsync("/api/auth/development-login", new { userId = user, password = "uat-test-only" })).EnsureSuccessStatusCode(); await Csrf(client); return client;
    }
    private static async Task Csrf(HttpClient client)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf"); client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
    }
    private static async Task<JsonElement> Write(HttpClient client, string path, object body, HttpStatusCode? expected = null, string? key = null)
    {
        client.DefaultRequestHeaders.Remove("Idempotency-Key"); client.DefaultRequestHeaders.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        var response = await client.PostAsJsonAsync(path, body);
        if (expected is not null) Assert.Equal(expected.Value, response.StatusCode); else Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
