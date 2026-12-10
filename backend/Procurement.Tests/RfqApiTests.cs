using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Procurement.Tests;

public sealed class RfqApiTests
{
    [Fact]
    public async Task Approved_request_flows_through_quote_comparison_independent_award_and_po_creation()
    {
        var path = Path.Combine(Path.GetTempPath(), $"procurement-rfq-{Guid.NewGuid():N}.db");
        var settings = new Dictionary<string, string?> { ["ConnectionStrings:ProcurementDb"] = $"Data Source={path}", ["Outbox:Enabled"] = "false" };
        ConfigureAccount(settings, "admin", "Admin"); ConfigureAccount(settings, "buyer", "Buyer", "Requester"); ConfigureAccount(settings, "reviewer", "Approver");
        using var host = new ProcurementTestFactory().WithWebHostBuilder(builder => { builder.UseEnvironment("Development"); builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings)); });
        using var admin = await Login(host, "admin"); using var buyer = await Login(host, "buyer"); using var reviewer = await Login(host, "reviewer");
        await Write(admin, "/api/procurement/catalog", new { legalEntityId = "LE-01", skuId = "SKU-RFQ", name = "RFQ test", uom = "EA", quantityStep = "1", serialRequired = false });
        var needBy = DateTimeOffset.UtcNow.AddMonths(1);
        await Write(admin, "/api/procurement/policies/budgets", new { legalEntityId = "LE-01", costCenter = "OPS", currency = "VND", period = needBy.ToString("yyyy-MM"), limitMinor = 10000 });
        var supplier = await Write(buyer, "/api/procurement/suppliers", new { legalEntityId = "LE-01", code = "SUP-RFQ", name = "RFQ supplier", countryCode = "VN", taxIdentity = "RFQ-TAX" });
        await Write(buyer, $"/api/procurement/suppliers/{Id(supplier)}/verify", new { expectedVersion = 1 });
        var supplierWithFreight = await Write(buyer, "/api/procurement/suppliers", new { legalEntityId = "LE-01", code = "SUP-RFQ-2", name = "RFQ supplier with freight", countryCode = "VN", taxIdentity = "RFQ-TAX-2" });
        await Write(buyer, $"/api/procurement/suppliers/{Id(supplierWithFreight)}/verify", new { expectedVersion = 1 });
        var request = await Write(buyer, "/api/procurement/requests", new { legalEntityId = "LE-01", code = "PR-RFQ", costCenter = "OPS", currency = "VND", needByUtc = needBy, lines = new[] { new { skuId = "SKU-RFQ", uom = "EA", quantity = 2, unitPriceMinor = 100 } } });
        await Write(buyer, $"/api/procurement/requests/{Id(request)}/submit", new { expectedVersion = 1 });
        await Write(reviewer, $"/api/procurement/requests/{Id(request)}/approve", new { expectedVersion = 2, reason = "Approved demand" });
        var rfq = await Write(buyer, "/api/procurement/rfqs", new { legalEntityId = "LE-01", purchaseRequestId = Id(request), code = "RFQ-UAT", warehouseId = "WH", dueAtUtc = DateTimeOffset.UtcNow.AddDays(5) });
        var list = await buyer.GetFromJsonAsync<JsonElement>("/api/procurement/rfqs?legalEntityId=LE-01");
        Assert.Contains(list.EnumerateArray(), item => Id(item) == Id(rfq));
        var invited = await Write(buyer, $"/api/procurement/rfqs/{Id(rfq)}/invitations", new { supplierId = Id(supplier) });
        var invitedWithFreight = await Write(buyer, $"/api/procurement/rfqs/{Id(rfq)}/invitations", new { supplierId = Id(supplierWithFreight) });
        var detail = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/rfqs/{Id(rfq)}"); var rfqLineId = detail.GetProperty("lines")[0].GetProperty("id").GetGuid();
        var pdfFixture = "%PDF-1.4\n%%EOF\n"u8.ToArray();
        var quoteUrl = $"/api/procurement/rfqs/{Id(rfq)}/quotes/{Id(invited)}";
        var invalidFile = await Write(buyer, quoteUrl, new { expectedVersion = 1, evidenceBase64 = "YmFkIGZpbGU=", paymentTerms = "DueOnReceipt", leadTimeDays = 3, validUntilUtc = DateTimeOffset.UtcNow.AddDays(10), logisticsCostMinor = 0, otherCostMinor = 0, lines = new[] { new { rfqLineId, unitPriceMinor = 100 } } }, HttpStatusCode.BadRequest);
        Assert.Equal("RFQ_EVIDENCE_INVALID", invalidFile.GetProperty("code").GetString());
        var quote = await Write(buyer, $"/api/procurement/rfqs/{Id(rfq)}/quotes/{Id(invited)}", new { expectedVersion = 1, evidenceReference = (string?)null, evidenceBase64 = Convert.ToBase64String(pdfFixture), paymentTerms = "DueOnReceipt", leadTimeDays = 3, validUntilUtc = DateTimeOffset.UtcNow.AddDays(10), logisticsCostMinor = 0, otherCostMinor = 0, lines = new[] { new { rfqLineId, unitPriceMinor = 100 } } });
        Assert.Equal("200", quote.GetProperty("totalCostMinor").GetString());
        using var evidence = await reviewer.GetAsync(quoteUrl + "/evidence");
        Assert.Equal(HttpStatusCode.OK, evidence.StatusCode);
        Assert.Equal("attachment", evidence.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(pdfFixture, await evidence.Content.ReadAsByteArrayAsync());
        using var anonymous = host.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(quoteUrl + "/evidence")).StatusCode);
        var freightQuote = await Write(buyer, $"/api/procurement/rfqs/{Id(rfq)}/quotes/{Id(invitedWithFreight)}", new { expectedVersion = 1, evidenceReference = "signed-quote-with-freight.pdf", paymentTerms = "DueOnReceipt", leadTimeDays = 3, validUntilUtc = DateTimeOffset.UtcNow.AddDays(10), logisticsCostMinor = 30, otherCostMinor = 0, lines = new[] { new { rfqLineId, unitPriceMinor = 100 } } });
        Assert.Equal("230", freightQuote.GetProperty("totalCostMinor").GetString());
        await Write(buyer, $"/api/procurement/rfqs/{Id(rfq)}/award", new { expectedVersion = 5, quoteId = Id(invited), reason = "Self review", evidenceReference = "self" }, HttpStatusCode.Forbidden);
        var costGuard = await Write(reviewer, $"/api/procurement/rfqs/{Id(rfq)}/award", new { expectedVersion = 5, quoteId = Id(invitedWithFreight), reason = "Selected offer", evidenceReference = "reviewed-quote" }, HttpStatusCode.Conflict);
        Assert.Equal("PO_ADDITIONAL_COST_CAPTURE_REQUIRED", costGuard.GetProperty("code").GetString());
        var award = await Write(reviewer, $"/api/procurement/rfqs/{Id(rfq)}/award", new { expectedVersion = 5, quoteId = Id(invited), reason = "Best evaluated offer", evidenceReference = "reviewed-quote" });
        Assert.Equal("Awarded", award.GetProperty("status").GetString());
        var po = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/orders/{award.GetProperty("purchaseOrderId").GetGuid()}");
        Assert.Equal("PO-RFQ-UAT", po.GetProperty("code").GetString()); Assert.Equal("2", po.GetProperty("lines")[0].GetProperty("orderedQuantity").GetString());
        var finalRfq = await buyer.GetFromJsonAsync<JsonElement>($"/api/procurement/rfqs/{Id(rfq)}"); Assert.Equal("Awarded", finalRfq.GetProperty("status").GetString());
        var repeatedAward = await Write(reviewer, $"/api/procurement/rfqs/{Id(rfq)}/award", new { expectedVersion = 4, quoteId = Id(invited), reason = "Repeat", evidenceReference = "reviewed" }, HttpStatusCode.Conflict);
        Assert.Equal(409, repeatedAward.GetProperty("status").GetInt32());
    }

    private static void ConfigureAccount(IDictionary<string, string?> settings, string user, params string[] roles)
    {
        settings[$"DevelopmentAccounts:{user}:Password"] = "rfq-test-only"; settings[$"DevelopmentAccounts:{user}:LegalEntities:0"] = "LE-01"; settings[$"DevelopmentAccounts:{user}:Warehouses:0"] = "*";
        for (var i = 0; i < roles.Length; i++) settings[$"DevelopmentAccounts:{user}:Roles:{i}"] = roles[i];
    }
    private static Guid Id(JsonElement json) => json.GetProperty("id").GetGuid();
    private static async Task<HttpClient> Login(WebApplicationFactory<Program> host, string user)
    {
        var client = host.CreateClient(new() { HandleCookies = true }); await Csrf(client);
        (await client.PostAsJsonAsync("/api/auth/development-login", new { userId = user, password = "rfq-test-only" })).EnsureSuccessStatusCode(); await Csrf(client); return client;
    }
    private static async Task Csrf(HttpClient client)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf"); client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
    }
    private static async Task<JsonElement> Write(HttpClient client, string path, object body, HttpStatusCode? expected = null)
    {
        client.DefaultRequestHeaders.Remove("Idempotency-Key"); client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await client.PostAsJsonAsync(path, body); var content = await response.Content.ReadAsStringAsync();
        if (expected is not null) Assert.Equal(expected.Value, response.StatusCode); else Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode} {content}");
        return JsonDocument.Parse(content.Length == 0 ? "{}" : content).RootElement.Clone();
    }
}
