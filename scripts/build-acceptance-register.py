"""Build the release checklist from extracted workbook rows; never infer acceptance from tests."""
import csv
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
source = json.loads((ROOT / "docs/requirements/procurement-source.json").read_text(encoding="utf-8"))
groups = {
    "PROC-F01": ("SuppliersController", "api-suppliers", "SupplierApiTests;SupplierAccountTests;SupplierHistoryTests", "Partial", "Normalization and immutable history implemented; approved identity-reuse exceptions and final browser UAT remain."),
    "PROC-F02": ("RequestsController", "api-requests", "CatalogValidationTests;UnknownPriceTests;RequestCancellationTests;ProcurementUatTests", "Partial", "Independent price clarification and repriced submission implemented; final browser UAT remains."),
    "PROC-F04": ("RequestsController;ApprovalPoliciesController", "api-requests;api-approval-policies", "ApprovalPolicyTests;BudgetConcurrencyTests;RequestCancellationTests", "Partial", "Configured same-currency approval is implemented; FX policy has not been declared."),
    "PROC-F05": ("OrdersController;OrderAmendmentsController;OrderCancellationsController", "api-orders;api-order-amendments;api-order-cancellations", "OrderAllocationTests;OrderAmendmentTests;OrderCancellationTests", "Partial", "Reconciliation after receipt/invoice and Connected amendment/cancellation remain open."),
    "PROC-F07": ("ReceiptsController;ReceiptCorrectionsController;H02Controller", "api-receipts;api-receipt-entry;api-receipt-corrections;api-receipt-serial-history", "ReceiptFlowTests;ReceiptDefectTests;ReceiptSerialTests;SerialLifecycleTests;ReceiptCorrectionTests;SupplierApiTests", "Partial", "Local serial/disposition implemented; positive over-receipt authorization and browser acceptance remain open."),
    "PROC-F08": ("InvoicesController;AdvancesController;H10Controller;H11Controller", "api-matching;api-invoice-entry;api-invoice-reallocation;api-advances", "InvoiceAllocationTests;MatchingAssessmentTests;MatchingToleranceTests;LocalMatchApprovalTests;AdvanceTests;SupplierApiTests", "Partial", "Multi-line entry, price-tolerance policy and independent Standalone matching approval implemented; final browser acceptance remains. External linking postponed."),
    "PROC-F09": ("OrdersController;VendorClaimsController;H09Controller;H11Controller", "api-claims;api-vendor-defects", "OrderClosureTests;PhysicalReturnTests;SerialLifecycleTests;VendorDefectMappingTests", "Partial", "H09 replacement-receipt proof and Connected physical return contract remain open."),
}
overrides = {
    "PROC-BR009": "Unknown-price reason/independent acceptance and confirmed-price resubmission are implemented; zero-price issue remains held.",
    "PROC-BR016": "Approval tier snapshots are implemented; mixed-currency demand requires a declared FX policy.",
    "PROC-BR019": "Explicit shared demand grouping and split reason implemented; fabricated separate references cannot be detected heuristically.",
    "PROC-BR032": "Currently zero over-receipt tolerance; no configurable approved SKU/PO tolerance.",
    "PROC-BR033": "Immutable defect reason/disposition implemented; rejected-goods handover is required if return was selected. Browser UAT pending.",
    "PROC-BR034": "Shared active serial cap, immutable disposition and return/correction migration tests implemented; browser lifecycle acceptance pending.",
    "PROC-BR036": "Versioned currency-specific price tolerance and independent local approval implemented; quantity allocation remains strict. Existing Finance evidence cannot be overridden.",
    "PROC-BR044": "Procurement creates no stock ledger; Standalone handover evidence implemented. Connected outcome adapter not accepted.",
    "PROC-BR045": "Capped H11 approved/applied credit linked to original payable/invoice/case tested locally; live Finance acceptance pending.",
}
uat = {
    "PROC-SA": ("OrdersController;ReceiptsController", "api-orders;api-receipts", "ReceiptFlowTests;ProcurementUatTests", "Partial", "Core 100/98/96 +2 replay is covered; final full UI UAT still required."),
    "IT-05": ("H02Controller;ReceiptsController", "api-orders;api-receipts", "ReceiptFlowTests;SupplierApiTests", "Partial", "Local fixture/HTTP coverage only; live WMS not accepted."),
    "PROC-IM": ("ImportsController", "api-imports", "ImportFlowTests;ImportCorrectionTests;MasterAndPoImportTests;ProcurementUatTests", "Partial", "Complete mixed-aggregate race/restart and browser import/correction acceptance."),
    "PROC-EX": ("ExceptionsController", "api-exceptions", "ExceptionFlowTests;ProcurementUatTests", "Partial", "Verified outcome/independent review implemented; full role matrix and owner/due acceptance remain."),
    "PROC-SC": ("All scoped queries and commands", "All API screens", "WarehouseScopeTests;SupplierApiTests;ReportTests;ProcurementUatTests", "Partial", "Two-warehouse list/detail/write/import/export HTTP matrix implemented; final browser/adversarial review pending."),
    "PROC-SW": ("SourcesController;SourceDrain;OutboxDelivery", "api-configuration;api-source-drain", "SourceSwitchTests;OutboxTests", "Partial", "Outbox/lease drain and expanded manifest implemented. Mapping verification, registered target checkpoint and owner acceptance remain."),
}
rows = []
for sheet in source["sheets"]:
    if sheet["name"] not in ("BR PROC", "UAT r2"):
        continue
    for row in sheet["rows"]:
        cells = {"".join(c for c in key if c.isalpha()): value for key, value in row["cells"].items()}
        identifier = cells.get("A", "")
        if sheet["name"] == "BR PROC" and identifier.startswith("PROC-BR"):
            feature = cells["B"]; priority = cells["D"]
            mapping = groups.get(feature, ("", "", "", "Backlog", "Outside the approved Must-have first release; preserve original priority."))
            requirement = cells["F"]
        elif sheet["name"] == "UAT r2" and identifier in uat:
            feature = "UAT"; priority = "Release gate"; mapping = uat[identifier]; requirement = cells["F"]
        else:
            continue
        endpoints, ui, tests, status, gap = mapping
        rows.append({"id": identifier, "feature": feature, "priority": priority, "sourceSheet": sheet["name"], "sourceRow": row["row"], "requirement": requirement, "implementation": endpoints, "frontend": ui, "testCandidates": tests, "status": status, "remaining": overrides.get(identifier, gap), "acceptance": "Not signed off"})
target = ROOT / "docs/requirements/acceptance-register.csv"
with target.open("w", encoding="utf-8-sig", newline="") as stream:
    writer = csv.DictWriter(stream, fieldnames=rows[0].keys()); writer.writeheader(); writer.writerows(rows)
print(json.dumps({"rows": len(rows), "mustHaveBRs": sum(r["priority"] == "Must have" for r in rows), "uatGates": sum(r["feature"] == "UAT" for r in rows), "sourceSha256": source["sha256"]}))
