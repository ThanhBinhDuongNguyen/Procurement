using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class SupplierApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> factory;
    public SupplierApiTests(WebApplicationFactory<Program> factory)
    {
        var db = Path.Combine(Path.GetTempPath(), $"procurement-tests-{Guid.NewGuid():N}.db");
        this.factory = factory.WithWebHostBuilder(builder => { builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development"); builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:ProcurementDb"] = $"Data Source={db}", ["DevelopmentAccounts:buyer:Password"] = "test-only-password", ["DevelopmentAccounts:buyer:Roles:0"] = "Buyer", ["DevelopmentAccounts:buyer:LegalEntities:0"] = "LE-01", ["DevelopmentAccounts:buyer:Warehouses:0"] = "*", ["IntegrationClients:wms:Token"] = "test-connector-only", ["IntegrationClients:wms:Source"] = "WMS", ["IntegrationClients:wms:LegalEntities:0"] = "LE-01", ["IntegrationClients:wms:Warehouses:0"] = "WH" })); });
    }
    [Fact]
    public async Task Supplier_requires_login_and_verified_transition_requires_expected_version()
    {
        using var client = factory.CreateClient(new() { HandleCookies = true });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/procurement/suppliers?legalEntityId=LE-01")).StatusCode);
        await SetCsrf(client);
        (await client.PostAsJsonAsync("/api/auth/development-login", new { userId = "buyer", password = "test-only-password", legalEntityId = "SPOOFED", roles = new[] { "Admin" } })).EnsureSuccessStatusCode();
        await SetCsrf(client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/procurement/suppliers?legalEntityId=SPOOFED")).StatusCode);
        var actor = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("buyer", actor.GetProperty("userId").GetString());
        Assert.Equal("Buyer", actor.GetProperty("roles")[0].GetString());
        Assert.Equal("LE-01", actor.GetProperty("legalEntities")[0].GetString());
        client.DefaultRequestHeaders.Add("Idempotency-Key", "supplier-create");
        var created = await client.PostAsJsonAsync("/api/procurement/suppliers", new { legalEntityId = "LE-01", code = "SUP-TEST", name = "Supplier test", countryCode = "VN", taxIdentity = "0101" });
        created.EnsureSuccessStatusCode(); var item = await created.Content.ReadFromJsonAsync<SupplierResult>();
        client.DefaultRequestHeaders.Remove("Idempotency-Key"); client.DefaultRequestHeaders.Add("Idempotency-Key", "verify-stale");
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/procurement/suppliers/{item!.id}/verify", new { expectedVersion = 99 })).StatusCode);
        client.DefaultRequestHeaders.Remove("Idempotency-Key"); client.DefaultRequestHeaders.Add("Idempotency-Key", "verify-valid");
        (await client.PostAsJsonAsync($"/api/procurement/suppliers/{item.id}/verify", new { expectedVersion = 1 })).EnsureSuccessStatusCode();
    }
    private sealed record SupplierResult(Guid id);
    [Fact]
    public async Task Login_case_alias_cannot_bypass_creator_separation_of_duties()
    {
        using var roleFactory = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["DevelopmentAccounts:buyer:Roles:1"] = "Requester", ["DevelopmentAccounts:buyer:Roles:2"] = "Approver" })));
        using var client = roleFactory.CreateClient(new() { HandleCookies = true }); await SetCsrf(client);
        var signedIn = await client.PostAsJsonAsync("/api/auth/development-login", new { userId = "BUYER", password = "test-only-password" }); signedIn.EnsureSuccessStatusCode(); await SetCsrf(client);
        Assert.Equal("buyer", (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetString());
        Guid id;
        using (var scope = roleFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var request = new PurchaseRequest { LegalEntityId = "LE-01", Code = "CASE-SOD", CostCenter = "CC", Currency = "VND", CreatedBy = "buyer", Status = RequestStatus.Submitted }; db.PurchaseRequests.Add(request); id = request.Id; await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Add("Idempotency-Key", "case-self-approval");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/procurement/requests/{id}/approve", new { expectedVersion = 1, reason = "same account different casing" })).StatusCode);
    }
    [Fact]
    public async Task Multi_line_invoice_preserves_Int64_string_prices_and_rejects_unsafe_numeric_input()
    {
        using var apFactory = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["DevelopmentAccounts:buyer:Roles:1"] = "Ap" })));
        using var client = apFactory.CreateClient(new() { HandleCookies = true }); await SetCsrf(client);
        (await client.PostAsJsonAsync("/api/auth/development-login", new { userId = "buyer", password = "test-only-password" })).EnsureSuccessStatusCode(); await SetCsrf(client);
        Guid orderId, firstLineId, secondLineId;
        using (var scope = apFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var order = new PurchaseOrder { LegalEntityId = "LE-01", Code = "MULTI-INVOICE", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Open }; orderId = order.Id;
            var first = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU1", Uom = "EA", OrderedQuantity = 2, AcceptedQuantity = 2, UnitPriceMinor = 9007199254740993L };
            var second = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU2", Uom = "EA", OrderedQuantity = 1, AcceptedQuantity = 1, UnitPriceMinor = 10 };
            firstLineId = first.Id; secondLineId = second.Id; order.Lines.AddRange(new[] { first, second }); db.PurchaseOrders.Add(order); await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Add("Idempotency-Key", "multi-invoice");
        var body = new { legalEntityId = "LE-01", purchaseOrderId = orderId, invoiceNumber = "MULTI", evidenceReference = "invoice scan", lines = new[] { new { purchaseOrderLineId = firstLineId, quantity = "1.25", unitPriceMinor = "9007199254740993" }, new { purchaseOrderLineId = secondLineId, quantity = "1", unitPriceMinor = "10" } } };
        var firstWrite = await client.PostAsJsonAsync("/api/procurement/invoices", body); firstWrite.EnsureSuccessStatusCode();
        var replay = await client.PostAsJsonAsync("/api/procurement/invoices", body); replay.EnsureSuccessStatusCode(); Assert.Equal(await firstWrite.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        var id = (await firstWrite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var detail = await client.GetFromJsonAsync<JsonElement>($"/api/procurement/invoices/{id}");
        Assert.Equal(2, detail.GetProperty("lines").GetArrayLength());
        var line = detail.GetProperty("lines").EnumerateArray().Single(x => x.GetProperty("purchaseOrderLineId").GetGuid() == firstLineId);
        Assert.Equal("9007199254740993", line.GetProperty("unitPriceMinor").GetString()); Assert.Equal("1.25", line.GetProperty("quantity").GetString());
        client.DefaultRequestHeaders.Remove("Idempotency-Key"); client.DefaultRequestHeaders.Add("Idempotency-Key", "unsafe-number");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/procurement/invoices", new { legalEntityId = "LE-01", purchaseOrderId = orderId, invoiceNumber = "UNSAFE", evidenceReference = "scan", lines = new[] { new { purchaseOrderLineId = firstLineId, quantity = "1", unitPriceMinor = 9007199254740993L } } })).StatusCode);
        using var verify = apFactory.Services.CreateScope(); Assert.Equal(1, await verify.ServiceProvider.GetRequiredService<ProcurementDbContext>().SupplierInvoices.CountAsync());
    }
    [Theory]
    [InlineData("Roles:0", "Requester")]
    [InlineData("LegalEntities:0", "OTHER")]
    [InlineData("Password", "rotated-test-only")]
    [InlineData("Password", null)]
    [InlineData("Warehouses:0", "WH-REVOKED")]
    public async Task Existing_cookie_is_rejected_when_server_account_or_grants_change(string field, string? value)
    {
        using var client = factory.CreateClient(new() { HandleCookies = true }); await SetCsrf(client);
        (await client.PostAsJsonAsync("/api/auth/development-login", new { userId = "buyer", password = "test-only-password" })).EnsureSuccessStatusCode(); await SetCsrf(client);
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        factory.Services.GetRequiredService<IConfiguration>()["DevelopmentAccounts:buyer:" + field] = value;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/procurement/suppliers?legalEntityId=LE-01")).StatusCode);
        client.DefaultRequestHeaders.Add("Idempotency-Key", "revoked-session-write");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/procurement/suppliers", new { legalEntityId = "LE-01", code = "DENIED", name = "Denied", countryCode = "VN", taxIdentity = "DENIED" })).StatusCode);
        using var scope = factory.Services.CreateScope(); Assert.Empty(await scope.ServiceProvider.GetRequiredService<ProcurementDbContext>().Suppliers.ToListAsync());
    }
    [Fact]
    public async Task H09_vendor_event_without_mapping_stays_waiting_and_replay_has_no_second_effect()
    {
        using var client = factory.CreateClient(); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-connector-only");
        var payload = new { messageId = "rma-message", contractId = "H09", schemaVersion = 2, kind = "EVENT", source = "WMS", target = "PROC", legalEntityId = "LE-01", correlationId = "rma-corr", occurredAt = "2026-11-27T00:00:00Z", recordedAt = "2026-11-27T00:00:01Z", idempotencyKey = "rma:qc", data = new { rmaId = "RMA1", qcId = "RMAQC1", grnId = "RETURN-GRN", orderLineId = "OMS-LINE1", skuId = "SKU", qty = "1", observedSerials = Array.Empty<string>(), disposition = "QUARANTINE", defectParty = "VENDOR", evidenceRef = "return-photos" } };
        var first = await client.PostAsJsonAsync("/internal/contracts/H09/events", payload); first.EnsureSuccessStatusCode();
        var replay = await client.PostAsJsonAsync("/internal/contracts/H09/events", payload); replay.EnsureSuccessStatusCode(); Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/internal/contracts/H09/events", payload with { messageId = "changed" })).StatusCode);
        using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
        var value = await db.VendorDefectCases.SingleAsync(); Assert.Equal("WaitingEvidence", value.Status); Assert.Null(value.PurchaseOrderLineId); Assert.Contains("return-photos", value.PayloadJson);
        Assert.Equal(ExceptionStatus.WaitingExternal, (await db.ExceptionCases.SingleAsync()).Status);
        Assert.Equal(0, await db.PurchaseOrderLines.CountAsync()); Assert.Equal(0, await db.CreditNoteReferences.CountAsync());
        Assert.Equal(1, await db.InboxMessages.CountAsync());
    }
    [Fact]
    public async Task H11_applied_requires_approval_and_cannot_reuse_or_exceed_payable()
    {
        using var financeFactory = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["IntegrationClients:fin:Token"] = "finance-test-only", ["IntegrationClients:fin:Source"] = "FIN", ["IntegrationClients:fin:LegalEntities:0"] = "LE-01" })));
        using var client = financeFactory.CreateClient(); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "finance-test-only");
        Guid invoiceId; Guid caseId;
        using (var scope = financeFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var supplier = new Supplier { LegalEntityId = "LE-01", Code = "SUP", Name = "Test", CountryCode = "VN", TaxIdentity = "TEST" }; db.Suppliers.Add(supplier);
            var order = new PurchaseOrder { LegalEntityId = "LE-01", Code = "H11PO", SupplierId = supplier.Id, WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Open };
            var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 10, AcceptedQuantity = 10, UnitPriceMinor = 10 }; order.Lines.Add(line); db.PurchaseOrders.Add(order);
            var invoice = new SupplierInvoice { LegalEntityId = "LE-01", SupplierId = supplier.Id, PurchaseOrderId = order.Id, InvoiceNumber = "H11INV", Currency = "VND", EvidenceReference = "invoice" }; invoiceId = invoice.Id;
            invoice.Lines.Add(new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = line.Id, Quantity = 10, UnitPriceMinor = 10 }); db.SupplierInvoices.Add(invoice);
            var projection = new FinanceMatchProjection { LegalEntityId = "LE-01", MatchId = "match", MatchVersion = 1, SupplierInvoiceId = invoice.Id, Status = "HOLD", PayloadJson = "{}" }; caseId = projection.Id; db.FinanceMatchProjections.Add(projection); await db.SaveChangesAsync();
        }
        (await client.PostAsJsonAsync("/internal/finance/payable-evidence", new { legalEntityId = "LE-01", payableId = "PAY1", invoiceId, currency = "VND", openMinor = 100, sourceVersion = 1, evidenceReference = "finance-open-proof" })).EnsureSuccessStatusCode();
        object Payload(string memo, string status, int amount) => new { messageId = memo + status, contractId = "H11", schemaVersion = 2, kind = "EVENT", source = "FIN", target = "PROC", legalEntityId = "LE-01", correlationId = "adjustment", occurredAt = "2026-11-27T00:00:00Z", recordedAt = "2026-11-27T00:00:01Z", idempotencyKey = memo + status, data = new { memoId = memo, approvalRef = "approval-proof", vendorId = "SUP", legalEntityId = "LE-01", sourceCaseId = caseId.ToString(), payableId = "PAY1", amountMinor = amount, currency = "VND", status } };
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/internal/contracts/H11/events", Payload("memo1", "APPLIED", 70))).StatusCode);
        (await client.PostAsJsonAsync("/internal/contracts/H11/events", Payload("memo1", "APPROVED", 70))).EnsureSuccessStatusCode();
        var applied = await client.PostAsJsonAsync("/internal/contracts/H11/events", Payload("memo1", "APPLIED", 70)); applied.EnsureSuccessStatusCode();
        var replay = await client.PostAsJsonAsync("/internal/contracts/H11/events", Payload("memo1", "APPLIED", 70)); replay.EnsureSuccessStatusCode(); Assert.Equal(await applied.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        (await client.PostAsJsonAsync("/internal/contracts/H11/events", Payload("memo2", "APPROVED", 50))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync("/internal/contracts/H11/events", Payload("memo2", "APPLIED", 50))).StatusCode);
        using var verify = financeFactory.Services.CreateScope(); var context = verify.ServiceProvider.GetRequiredService<ProcurementDbContext>();
        Assert.Equal(30, (await context.FinancePayableEvidence.SingleAsync()).RemainingMinor); Assert.Equal(1, await context.CreditNoteReferences.CountAsync()); Assert.Equal(3, await context.VendorAdjustments.CountAsync());
    }
    [Fact]
    public async Task H10_projection_requires_matching_evidence_and_monotonic_version()
    {
        using var financeFactory = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["IntegrationClients:fin:Token"] = "finance-test-only", ["IntegrationClients:fin:Source"] = "FIN", ["IntegrationClients:fin:LegalEntities:0"] = "LE-01" })));
        using var client = financeFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "finance-test-only");
        Guid poLineId; Guid invoiceId;
        using (var scope = financeFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var order = new PurchaseOrder { LegalEntityId = "LE-01", Code = "H10PO", SupplierId = Guid.NewGuid(), WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Open };
            var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 10, AcceptedQuantity = 10, UnitPriceMinor = 100 }; order.Lines.Add(line); poLineId = line.Id;
            var receipt = new Receipt { LegalEntityId = "LE-01", PurchaseOrderId = order.Id, GrnId = "H10GRN", QcId = "QC", Status = ReceiptStatus.QcConfirmed };
            var grnLine = new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = line.Id, SourceGrnLineId = "source-grn-line", CountedQuantity = 10, AcceptedQuantity = 10 }; receipt.Lines.Add(grnLine);
            var invoice = new SupplierInvoice { LegalEntityId = "LE-01", SupplierId = order.SupplierId, PurchaseOrderId = order.Id, InvoiceNumber = "H10INV", Currency = "VND", EvidenceReference = "invoice" }; invoiceId = invoice.Id;
            var invoiceLine = new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = line.Id, Quantity = 10, UnitPriceMinor = 100 }; invoice.Lines.Add(invoiceLine);
            db.PurchaseOrders.Add(order); db.Receipts.Add(receipt); db.SupplierInvoices.Add(invoice); db.ReceiptInvoiceAllocations.Add(new ReceiptInvoiceAllocation { ReceiptLineId = grnLine.Id, SupplierInvoiceLineId = invoiceLine.Id, Quantity = 10 }); await db.SaveChangesAsync();
        }
        object Payload(int version, int amount = 1000) => new { messageId = "match-message-" + version, contractId = "H10", schemaVersion = 2, kind = "EVENT", source = "FIN", target = "PROC", legalEntityId = "LE-01", correlationId = "match-correlation", occurredAt = "2026-11-27T00:00:00Z", recordedAt = "2026-11-27T00:00:01Z", idempotencyKey = "match:" + version, data = new { matchId = "finance-match1", matchVersion = version, poId = "H10PO", invoiceId = invoiceId.ToString(), currency = "VND", status = "MATCHED", lines = new[] { new { poLineId = poLineId.ToString(), grnLineIds = new[] { "source-grn-line" }, eligibleQty = "10", invoicedQty = "10", eligibleMinor = amount, varianceMinor = 0 } } } };
        var response = await client.PostAsJsonAsync("/internal/contracts/H10/events", Payload(1)); response.EnsureSuccessStatusCode();
        var replay = await client.PostAsJsonAsync("/internal/contracts/H10/events", Payload(1)); replay.EnsureSuccessStatusCode(); Assert.Equal(await response.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/internal/contracts/H10/events", Payload(3))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/internal/contracts/H10/events", Payload(2, 999))).StatusCode);
        using var verify = financeFactory.Services.CreateScope(); var context = verify.ServiceProvider.GetRequiredService<ProcurementDbContext>();
        Assert.Equal(1, await context.FinanceMatchProjections.CountAsync()); Assert.Equal(1, await context.ReceiptInvoiceAllocations.CountAsync());
    }
    [Fact]
    public async Task H02_authenticated_schema_valid_event_is_applied_once()
    {
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/internal/contracts/H02/events", new { })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-connector-only");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/internal/contracts/H02/events", new { })).StatusCode);
        Guid lineId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var order = new PurchaseOrder { LegalEntityId = "LE-01", Code = "H02-PO", SupplierId = Guid.NewGuid(), WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued, IssuedVersion = 2, Version = 2 };
            var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 100, UnitPriceMinor = 10 }; order.Lines.Add(line); lineId = line.Id;
            db.PurchaseOrders.Add(order); db.SourceAuthorities.Add(new SourceAuthority { LegalEntityId = "LE-01", WarehouseId = "WH", Mode = "Connected", Writer = "WMS", Checkpoint = "test" }); await db.SaveChangesAsync();
        }
        var payload = new { messageId = "msg1", contractId = "H02", schemaVersion = 2, kind = "EVENT", source = "WMS", target = "PROC", legalEntityId = "LE-01", correlationId = "corr1", occurredAt = "2026-11-27T00:00:00Z", recordedAt = "2026-11-27T00:00:01Z", idempotencyKey = "grn1:qc1", data = new { grnId = "grn1", qcId = "qc1", poId = "H02-PO", poVersion = 2, warehouseId = "WH", lines = new[] { new { grnLineId = "source-line1", poLineId = lineId.ToString(), skuId = "SKU", uom = "EA", countedQty = "98", acceptedQty = "96", rejectedQty = "2", serials = Array.Empty<string>(), evidenceRef = "qc-proof" } } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/internal/contracts/H02/events", payload with { legalEntityId = "OTHER" })).StatusCode);
        var first = await client.PostAsJsonAsync("/internal/contracts/H02/events", payload); first.EnsureSuccessStatusCode();
        var replay = await client.PostAsJsonAsync("/internal/contracts/H02/events", payload); replay.EnsureSuccessStatusCode();
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        using var verify = factory.Services.CreateScope(); var context = verify.ServiceProvider.GetRequiredService<ProcurementDbContext>();
        Assert.Equal(96m, (await context.PurchaseOrderLines.SingleAsync()).AcceptedQuantity);
        Assert.Equal(1, await context.Receipts.CountAsync()); Assert.Equal(1, await context.InboxMessages.CountAsync());
    }
    [Fact]
    public async Task Write_commands_require_key_and_replay_canonical_payload_atomically()
    {
        using var client = factory.CreateClient(new() { HandleCookies = true }); await SetCsrf(client);
        (await client.PostAsJsonAsync("/api/auth/development-login", new { userId = "buyer", password = "test-only-password" })).EnsureSuccessStatusCode(); await SetCsrf(client);
        var body = new { legalEntityId = "LE-01", code = "REPLAY", name = "Replay", countryCode = "VN", taxIdentity = "REPLAY-TAX" };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/procurement/suppliers", body)).StatusCode);
        client.DefaultRequestHeaders.Add("Idempotency-Key", "stable-key");
        var first = await client.PostAsJsonAsync("/api/procurement/suppliers", body); first.EnsureSuccessStatusCode();
        var replay = await client.PostAsJsonAsync("/api/procurement/suppliers", new { taxIdentity = "REPLAY-TAX", countryCode = "VN", name = "Replay", code = "REPLAY", legalEntityId = "LE-01" });
        Assert.Equal(first.StatusCode, replay.StatusCode); Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/procurement/suppliers", body with { name = "Changed" })).StatusCode);
        var rows = await client.GetFromJsonAsync<JsonElement>("/api/procurement/suppliers?legalEntityId=LE-01"); Assert.Equal(1, rows.GetArrayLength());
    }
    [Fact]
    public async Task H02_serials_share_active_uniqueness_and_are_recorded_once()
    {
        using var client = factory.CreateClient(); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-connector-only");
        Guid lineId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
            var order = new PurchaseOrder { LegalEntityId = "LE-01", Code = "SERIAL-PO", WarehouseId = "WH", Currency = "VND", Status = OrderStatus.Issued, IssuedVersion = 2, Version = 2 };
            var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, SkuId = "SKU", Uom = "EA", OrderedQuantity = 2, UnitPriceMinor = 10, SerialRequired = true }; order.Lines.Add(line); lineId = line.Id;
            db.PurchaseOrders.Add(order); db.SourceAuthorities.Add(new SourceAuthority { LegalEntityId = "LE-01", WarehouseId = "WH", Mode = "Connected", Writer = "WMS", Checkpoint = "test" }); await db.SaveChangesAsync();
        }
        object Payload(string grn, string[] serials) => new { messageId = grn, contractId = "H02", schemaVersion = 2, kind = "EVENT", source = "WMS", target = "PROC", legalEntityId = "LE-01", correlationId = grn, occurredAt = "2026-11-28T00:00:00Z", recordedAt = "2026-11-28T00:00:01Z", idempotencyKey = grn, data = new { grnId = grn, qcId = "QC", poId = "SERIAL-PO", poVersion = 2, warehouseId = "WH", lines = new[] { new { grnLineId = grn + "-L1", poLineId = lineId.ToString(), skuId = "SKU", uom = "EA", countedQty = "1", acceptedQty = "1", rejectedQty = "0", serials, evidenceRef = "WMS serial inspection" } } } };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync("/internal/contracts/H02/events", Payload("MISSING", []))).StatusCode);
        var first = await client.PostAsJsonAsync("/internal/contracts/H02/events", Payload("GRN1", ["S1"])); first.EnsureSuccessStatusCode();
        var replay = await client.PostAsJsonAsync("/internal/contracts/H02/events", Payload("GRN1", ["S1"])); replay.EnsureSuccessStatusCode(); Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/internal/contracts/H02/events", Payload("GRN2", ["S1"]))).StatusCode);
        using var verify = factory.Services.CreateScope(); var context = verify.ServiceProvider.GetRequiredService<ProcurementDbContext>();
        Assert.Equal(1, await context.ReceiptSerials.CountAsync(x => x.IsActive)); Assert.Equal(1, await context.Receipts.CountAsync()); Assert.Equal(1m, (await context.PurchaseOrderLines.SingleAsync()).AcceptedQuantity);
    }
    private static async Task SetCsrf(HttpClient client)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
    }

    [Fact]
    public async Task Login_requires_csrf_and_configured_credentials()
    {
        using var client = factory.CreateClient(new() { HandleCookies = true });
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/development-login", new { userId = "buyer", password = "test-only-password" })).StatusCode);
        await SetCsrf(client);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/development-login", new { userId = "buyer", password = "incorrect" })).StatusCode);
    }
}
