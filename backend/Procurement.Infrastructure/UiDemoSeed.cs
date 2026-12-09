using Microsoft.EntityFrameworkCore;
using Procurement.Domain;

namespace Procurement.Infrastructure;

public static class UiDemoSeed
{
    public static async Task InitializeAsync(ProcurementDbContext db)
    {
        const string marker = "ui-demo-v1";
        const string legal = "LE-01";
        if (await db.AuditEvents.AnyAsync(x => x.Actor == marker)) return;
        var now = DateTimeOffset.UtcNow;
        (string Sku, string Name, long Price, long Cost)[] catalog =
        [
        ("DEMO-EAR-001", "Tai nghe Nexus Air", 349000L, 199000L),
        ("DEMO-HOM-014", "Den ban Lumi", 459000L, 260000L),
        ("DEMO-CBL-008", "Cap USB-C 1m", 99000L, 45000L),
        ("DEMO-SPK-004", "Loa Bluetooth S400", 699000L, 390000L),
        ("DEMO-KBD-005", "Ban phim Compact", 890000L, 510000L),
        ("DEMO-MSE-006", "Chuot Wireless", 249000L, 130000L),
        ("DEMO-HUB-007", "Hub USB-C 6 cong", 549000L, 300000L),
        ("DEMO-PWB-009", "Pin du phong 10000", 399000L, 220000L),
        ("DEMO-CAM-010", "Webcam Full HD", 599000L, 340000L),
        ("DEMO-STD-011", "Gia do laptop", 299000L, 160000L),
        ("DEMO-CHR-012", "Sac nhanh 30W", 329000L, 180000L),
        ("DEMO-BAG-013", "Tui chong soc laptop", 199000L, 90000L),
        ];
        foreach (var item in catalog)
            if (!await db.CatalogItems.AnyAsync(x => x.LegalEntityId == legal && x.SkuId == item.Sku))
                db.CatalogItems.Add(new CatalogItem { LegalEntityId = legal, SkuId = item.Sku, Name = item.Name, Uom = "EA", QuantityStep = 1, Purchasable = true });
        var suppliers = new List<Supplier>();
        for (var i = 1; i <= 6; i++)
        {
            var supplier = await db.Suppliers.FirstOrDefaultAsync(x => x.LegalEntityId == legal && x.Code == "DEMO-SUP-" + i);
            if (supplier == null)
            {
                supplier = new Supplier { LegalEntityId = legal, Code = "DEMO-SUP-" + i, Name = "Nha cung cap Demo " + i, CountryCode = "VN", TaxIdentity = "UI-DEMO-TAX-" + i,
                    Status = i == 5 ? SupplierStatus.Draft : i == 6 ? SupplierStatus.Blocked : SupplierStatus.Verified, PaymentAccountReference = "DEMO-ACCOUNT-" + i };
                db.Suppliers.Add(supplier);
            }
            suppliers.Add(supplier);
        }
        var period = now.ToString("yyyy-MM");
        var budget = await db.BudgetPolicies.FirstOrDefaultAsync(x => x.LegalEntityId == legal && x.CostCenter == "DEMO-OPS" && x.Currency == "VND" && x.Period == period);
        if (budget == null)
        {
            budget = new BudgetPolicy { LegalEntityId = legal, CostCenter = "DEMO-OPS", Currency = "VND", Period = period, LimitMinor = 500_000_000 };
            db.BudgetPolicies.Add(budget);
        }
        var requests = new List<PurchaseRequest>();
        for (var i = 0; i < 10; i++)
        {
            var item = catalog[i];
            var request = new PurchaseRequest { LegalEntityId = legal, Code = $"DEMO-PR-{i + 1:000}", CostCenter = "DEMO-OPS", Currency = "VND", CreatedBy = "buyer",
                DemandReference = "UI-DEMO-DEMAND-" + i, NeedByUtc = now.AddDays(3 + i), Status = i < 6 ? RequestStatus.Approved : new[] { RequestStatus.Draft, RequestStatus.Submitted, RequestStatus.Rejected, RequestStatus.PriceClarification }[i - 6] };
            request.Lines.Add(new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = item.Sku, Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = item.Cost });
            db.PurchaseRequests.Add(request); requests.Add(request);
            if (request.Status is RequestStatus.Approved or RequestStatus.Submitted or RequestStatus.Rejected)
                db.RequestRevisions.Add(new RequestRevision { PurchaseRequestId = request.Id, RequestVersion = request.Version, SubmittedBy = "buyer", SnapshotJson = System.Text.Json.JsonSerializer.Serialize(request), DemandAmountMinor = 100 * item.Cost, RequiredApprovalRole = "Approver" });
            if (request.Status == RequestStatus.Approved)
            {
                db.BudgetCommitments.Add(new BudgetCommitment { PurchaseRequestId = request.Id, BudgetPolicyId = budget.Id, AmountMinor = 100 * item.Cost });
                budget.CommittedMinor += 100 * item.Cost;
            }
            if (i >= 6) continue;
            var order = new PurchaseOrder { LegalEntityId = legal, Code = $"DEMO-PO-{i + 1:000}", SupplierId = suppliers[i % 4].Id, WarehouseId = "WH-DEMO", Currency = "VND",
                Status = i == 0 ? OrderStatus.Draft : i == 5 ? OrderStatus.Closed : i == 4 ? OrderStatus.PartiallyReceived : OrderStatus.Open, IssuedVersion = i == 0 ? null : 1 };
            var line = new PurchaseOrderLine { PurchaseOrderId = order.Id, PurchaseRequestLineId = request.Lines[0].Id, SourceLineCode = $"DEMO-PO-{i + 1:000}-L1", SkuId = item.Sku, Uom = "EA", OrderedQuantity = 100, UnitPriceMinor = item.Cost };
            order.Lines.Add(line); db.PurchaseOrders.Add(order);
            if (i == 0) continue;
            var accepted = i == 5 ? 100m : i == 4 ? 96m : 0m;
            var receipt = new Receipt { LegalEntityId = legal, GrnId = $"DEMO-GRN-{i:000}", QcId = $"DEMO-QC-{i:000}", PurchaseOrderId = order.Id, Status = accepted > 0 ? ReceiptStatus.QcConfirmed : ReceiptStatus.Recorded };
            receipt.Lines.Add(new ReceiptLine { ReceiptId = receipt.Id, PurchaseOrderLineId = line.Id, SourceGrnLineId = receipt.GrnId + "-L1", CountedQuantity = i == 4 ? 98 : 100,
                AcceptedQuantity = accepted, RejectedQuantity = i == 4 ? 2 : 0, EvidenceReference = "UI-DEMO-RECEIPT-" + i });
            line.AcceptedQuantity = accepted; line.RejectedQuantity = i == 4 ? 2 : 0;
            db.Receipts.Add(receipt);
            var invoice = new SupplierInvoice { LegalEntityId = legal, SupplierId = order.SupplierId, PurchaseOrderId = order.Id, InvoiceNumber = $"DEMO-INV-{i:000}", Currency = "VND", EvidenceReference = "UI-DEMO-INVOICE-" + i };
            invoice.Lines.Add(new SupplierInvoiceLine { SupplierInvoiceId = invoice.Id, PurchaseOrderLineId = line.Id, Quantity = 100, UnitPriceMinor = item.Cost });
            db.SupplierInvoices.Add(invoice);
        }
        for (var i = 0; i < 4; i++)
        {
            var c = new ExceptionCase { LegalEntityId = legal, ReferenceId = requests[6 + i].Code, Owner = "buyer", ReasonCode = new[] { "DEMO_MISSING_PRICE", "DEMO_PENDING_APPROVAL", "DEMO_QC_DIFFERENCE", "DEMO_SUPPLIER_REPLY" }[i],
                Status = new[] { ExceptionStatus.Open, ExceptionStatus.PendingClosure, ExceptionStatus.Open, ExceptionStatus.WaitingExternal }[i], Evidence = "UI DEMO - fictional evidence", DueAtUtc = now.AddDays(i - 1) };
            db.ExceptionCases.Add(c);
            db.ExceptionActivities.Add(new ExceptionActivity { ExceptionCaseId = c.Id, Actor = marker, Action = "Created", Evidence = "UI DEMO" });
        }
        db.AuditEvents.Add(new AuditEvent { LegalEntityId = legal, Actor = marker, Action = "DemoDataSeeded", AggregateId = marker, Detail = "Fictional local UI dataset; no external outbox messages" });
        await db.SaveChangesAsync();
    }
}
