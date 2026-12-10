# RFQ workflow contract

## Lifecycle

`POST /api/procurement/rfqs` snapshots the lines, quantities, currency and approved estimate from an approved PR. The caller must be a Buyer in the legal entity and have access to the requested receiving warehouse. RFQ codes are unique within a legal entity.

`POST /api/procurement/rfqs/{id}/invitations` records one invitation per verified supplier in the same legal entity. It does not send email or otherwise contact the supplier.

`POST /api/procurement/rfqs/{id}/quotes/{quoteId}` records a supplier response. Every RFQ line must have a nonnegative unit price. Supply `evidenceReference` or an `evidenceBase64` string for one PDF, PNG or JPG up to 5 MiB. Invalid files return `400 RFQ_EVIDENCE_INVALID` without recording the quote. A file requires access to the receiving warehouse and is committed in the same SQLite transaction as the quote. A submitted quote is immutable.

`GET /api/procurement/rfqs/{id}/quotes/{quoteId}/evidence` downloads the file as an attachment for an authorized Buyer, Approver or Admin in the legal entity and warehouse. RFQ detail reports `hasEvidenceFile` without transferring the file bytes.

`GET /api/procurement/rfqs` lists RFQs in one authorized legal entity. `GET /api/procurement/rfqs/{id}` returns the line snapshots and submitted quotes with TCO (`quantity × quoted unit price + logistics + other costs`) in the PR currency. Expired or incomplete quotes are flagged and are not eligible to win.

`POST /api/procurement/rfqs/{id}/award` requires Approver or Admin, a current RFQ version, a submitted nonexpired quote, reason and evidence reference. The reviewer must differ from the RFQ creator and the quote recorder. It creates the PO in the same transaction as the award and writes an audit event.

## Financial and operational controls

- Quote unit prices must equal the approved PR estimates before award-to-PO. A different price returns `409 REAPPROVAL_REQUIRED`; the system never bypasses the existing PR approval policy.
- Until PO lines can represent allocated freight and other landed costs, an offer with nonzero logistics or other costs is visible in TCO comparison but cannot be awarded (`PO_ADDITIONAL_COST_CAPTURE_REQUIRED`). This prevents the PO and payable amount from understating the supplier obligation.
- Awarded orders preserve the approved quantity, warehouse, currency, supplier verification and purchase-request line references. They use the same purchase-order lifecycle as manually created orders.
- TCO is compared in the PR currency; the service does not perform FX conversion.
- RFQ invitation records are internal. Vendor email delivery, response portal, tax-inclusive price rules, freight allocation across multiple lines and multi-currency evaluation require later integration/policy work.

## Runnable acceptance

The checked-in [Procurement Postman collection](../postman/procurement.collection.json) covers PR approval → RFQ → verified supplier invitation → quote evidence → buyer self-award rejection → independent award and PO creation. Rebuild it with `python scripts/build-postman.py`.
