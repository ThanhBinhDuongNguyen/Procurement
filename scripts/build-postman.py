"""Generate the checked-in, secret-free Procurement HTTP acceptance collection."""
import json
from pathlib import Path

items = []


def request(name, method, path, body=None, expected=200, script=(), key=None, csrf=True):
    headers = [{"key": "Content-Type", "value": "application/json"}]
    if method != "GET" and csrf:
        headers.append({"key": "X-CSRF-TOKEN", "value": "{{csrf}}"})
    if path.startswith("/api/procurement") and method != "GET":
        headers.append({"key": "Idempotency-Key", "value": key or "{{runId}}:" + str(len(items))})
    value = {"name": name, "request": {"method": method, "header": headers, "url": "{{baseUrl}}" + path}, "event": [{"listen": "test", "script": {"type": "text/javascript", "exec": [f'pm.test("HTTP {expected}", () => pm.response.to.have.status({expected}));', *script]}}]}
    if body is not None:
        value["request"]["body"] = {"mode": "raw", "raw": json.dumps(body), "options": {"raw": {"language": "json"}}}
    items.append(value)


def token():
    request("Get fresh CSRF", "GET", "/api/auth/csrf", script=['pm.collectionVariables.set("csrf", pm.response.json().token);'])


def login(user):
    token()
    request("Sign in " + user, "POST", "/api/auth/development-login", {"userId": "{{" + user + "User}}", "password": "{{" + user + "Password}}"})
    token()


def capture(name):
    return [f'pm.collectionVariables.set("{name}", pm.response.json().id);']


request("Anonymous is rejected", "GET", "/api/procurement/orders?legalEntityId={{entity}}", expected=401)
request("Login requires CSRF", "POST", "/api/auth/development-login", {"userId": "{{buyerUser}}", "password": "{{buyerPassword}}"}, expected=400, csrf=False)
login("admin")
request("Create catalog SKU", "POST", "/api/procurement/catalog", {"legalEntityId": "{{entity}}", "skuId": "{{runId}}-SKU", "name": "Acceptance item", "uom": "EA", "quantityStep": "1", "serialRequired": False})
request("Create budget policy", "POST", "/api/procurement/policies/budgets", {"legalEntityId": "{{entity}}", "costCenter": "{{runId}}", "currency": "VND", "period": "{{period}}", "limitMinor": 100000}, expected=201)
login("buyer")
request("Cross-entity list is rejected", "GET", "/api/procurement/orders?legalEntityId=FORBIDDEN", expected=403)
supplier = {"legalEntityId": "{{entity}}", "code": "{{runId}}-SUP", "name": "Acceptance supplier", "countryCode": "VN", "taxIdentity": "{{runId}}-TAX"}
request("Create supplier", "POST", "/api/procurement/suppliers", supplier, expected=201, key="{{runId}}:supplier", script=capture("supplierId"))
request("Replay supplier", "POST", "/api/procurement/suppliers", supplier, expected=201, key="{{runId}}:supplier", script=['pm.test("Same resource on replay", () => pm.expect(pm.response.json().id).to.eql(pm.collectionVariables.get("supplierId")));'])
request("Changed payload with same key conflicts", "POST", "/api/procurement/suppliers", {**supplier, "name": "Changed"}, expected=409, key="{{runId}}:supplier")
request("Stale supplier version", "POST", "/api/procurement/suppliers/{{supplierId}}/verify", {"expectedVersion": 99}, expected=409)
request("Verify supplier", "POST", "/api/procurement/suppliers/{{supplierId}}/verify", {"expectedVersion": 1})
request("Create PR", "POST", "/api/procurement/requests", {"legalEntityId": "{{entity}}", "code": "{{runId}}-PR", "costCenter": "{{runId}}", "currency": "VND", "needByUtc": "{{needBy}}", "lines": [{"skuId": "{{runId}}-SKU", "uom": "EA", "quantity": "100", "unitPriceMinor": 10}]}, expected=201, script=capture("requestId"))
request("Submit PR", "POST", "/api/procurement/requests/{{requestId}}/submit", {"expectedVersion": 1})
request("Buyer cannot approve", "POST", "/api/procurement/requests/{{requestId}}/approve", {"expectedVersion": 2, "reason": "Self review"}, expected=403)
login("reviewer")
request("Independent approval", "POST", "/api/procurement/requests/{{requestId}}/approve", {"expectedVersion": 2, "reason": "Acceptance review"})
login("buyer")
request("Read approved PR", "GET", "/api/procurement/requests/{{requestId}}", script=['pm.collectionVariables.set("prLineId", pm.response.json().lines[0].id);'])
request("Create RFQ from approved PR", "POST", "/api/procurement/rfqs", {"legalEntityId": "{{entity}}", "purchaseRequestId": "{{requestId}}", "code": "{{runId}}-RFQ", "warehouseId": "{{warehouse}}", "dueAtUtc": "{{rfqDue}}"}, expected=201, script=capture("rfqId"))
request("Invite verified supplier", "POST", "/api/procurement/rfqs/{{rfqId}}/invitations", {"supplierId": "{{supplierId}}"}, expected=201, script=['pm.collectionVariables.set("quoteId", pm.response.json().id);'])
request("Read RFQ lines", "GET", "/api/procurement/rfqs/{{rfqId}}", script=['pm.collectionVariables.set("rfqLineId", pm.response.json().lines[0].id);'])
request("Record supplier quote with evidence", "POST", "/api/procurement/rfqs/{{rfqId}}/quotes/{{quoteId}}", {"expectedVersion": 1, "evidenceReference": "signed-quote-acceptance", "evidenceBase64": "JVBERi0xLjQKJSVFT0YK", "paymentTerms": "DueOnReceipt", "leadTimeDays": 5, "validUntilUtc": "{{quoteValid}}", "logisticsCostMinor": 0, "otherCostMinor": 0, "lines": [{"rfqLineId": "{{rfqLineId}}", "unitPriceMinor": 10}]})
request("Download saved quote evidence", "GET", "/api/procurement/rfqs/{{rfqId}}/quotes/{{quoteId}}/evidence", script=[
    'pm.test("Evidence is downloaded as a file", () => pm.expect(pm.response.headers.get("Content-Disposition")).to.match(/^attachment/i));',
    'pm.test("Evidence keeps its PDF bytes", () => pm.expect(pm.response.text()).to.include("%PDF-1.4"));'
])
request("Buyer cannot award own RFQ", "POST", "/api/procurement/rfqs/{{rfqId}}/award", {"expectedVersion": 3, "quoteId": "{{quoteId}}", "reason": "Self approval", "evidenceReference": "none"}, expected=403)
login("reviewer")
request("Independent RFQ award creates PO", "POST", "/api/procurement/rfqs/{{rfqId}}/award", {"expectedVersion": 3, "quoteId": "{{quoteId}}", "reason": "Lowest valid total cost", "evidenceReference": "reviewed-quote"}, script=['pm.collectionVariables.set("orderId", pm.response.json().purchaseOrderId);'])
login("buyer")
request("Issue PO", "POST", "/api/procurement/orders/{{orderId}}/issue", {"expectedVersion": 1})
request("Read PO", "GET", "/api/procurement/orders/{{orderId}}", script=['pm.collectionVariables.set("poLineId", pm.response.json().lines[0].id);'])
qc = {"legalEntityId": "{{entity}}", "grnId": "{{runId}}-GRN", "qcId": "{{runId}}-QC", "purchaseOrderId": "{{orderId}}", "lines": [{"purchaseOrderLineId": "{{poLineId}}", "counted": "98", "accepted": "96", "rejected": "2", "evidenceReference": "acceptance-evidence"}]}
request("Record QC 98 counted / 96 accepted", "POST", "/api/procurement/receipts/qc-confirm", qc, key="{{runId}}:qc", script=capture("receiptId"))
request("Replay QC has same receipt", "POST", "/api/procurement/receipts/qc-confirm", qc, key="{{runId}}:qc", script=['pm.test("Same receipt", () => pm.expect(pm.response.json().id).to.eql(pm.collectionVariables.get("receiptId")));'])
request("PO obligation is four, not two", "GET", "/api/procurement/orders/{{orderId}}", script=['pm.test("Accepted only obligation", () => pm.expect(pm.response.json().lines[0].openQuantity).to.eql("4"));'])
request("Receipt detail evidence", "GET", "/api/procurement/receipts/{{receiptId}}", script=['pm.test("QC persisted", () => pm.expect(pm.response.json().lines[0].acceptedQty).to.eql("96"));', 'pm.collectionVariables.set("receiptLineId", pm.response.json().lines[0].id);'])
request("Receipt list", "GET", "/api/procurement/receipts?legalEntityId={{entity}}")
request("Invalid pagination", "GET", "/api/procurement/receipts?legalEntityId={{entity}}&page=0", expected=400)
request("Unknown receipt", "GET", "/api/procurement/receipts/00000000-0000-0000-0000-000000000001", expected=404)
request("Premature PO closure blocked", "POST", "/api/procurement/orders/{{orderId}}/close", {"expectedVersion": 3, "reason": "Premature", "evidenceReference": "acceptance"}, expected=409)
for suffix in ("B1", "B2"):
    replacement = {**qc, "grnId": "{{runId}}-" + suffix, "qcId": suffix, "lines": [{"purchaseOrderLineId": "{{poLineId}}", "counted": "2", "accepted": "2", "rejected": "0", "evidenceReference": "replacement-QC"}]}
    request("Receive replacement " + suffix, "POST", "/api/procurement/receipts/qc-confirm", replacement, script=capture("receipt" + suffix))
    request("Read replacement evidence " + suffix, "GET", "/api/procurement/receipts/{{receipt" + suffix + "}}", script=['pm.collectionVariables.set("line' + suffix + '", pm.response.json().lines[0].id);'])
request("Replacement completes quantity", "GET", "/api/procurement/orders/{{orderId}}", script=['pm.test("No open quantity", () => pm.expect(pm.response.json().lines[0].openQuantity).to.eql("0"));'])
request("Record damaged goods quarantine evidence", "POST", "/api/procurement/receipts/{{receiptId}}/defect-dispositions", {"expectedOrderVersion": 5, "receiptLineId": "{{receiptLineId}}", "reasonCode": "DAMAGED", "disposition": "Quarantine", "evidenceReference": "quarantine-location-and-photos"})
request("Record invoice for completed quantity", "POST", "/api/procurement/invoices", {"legalEntityId": "{{entity}}", "purchaseOrderId": "{{orderId}}", "invoiceNumber": "{{runId}}-INV", "evidenceReference": "invoice-scan", "lines": [{"purchaseOrderLineId": "{{poLineId}}", "quantity": "100", "unitPriceMinor": "10"}]}, script=capture("invoiceId"))
request("Read invoice line", "GET", "/api/procurement/invoices/{{invoiceId}}", script=['pm.collectionVariables.set("invoiceLineId", pm.response.json().lines[0].id);'])
request("Allocate three QC receipts", "POST", "/api/procurement/invoices/{{invoiceId}}/allocate", {"expectedVersion": 1, "lines": [{"receiptLineId": "{{receiptLineId}}", "invoiceLineId": "{{invoiceLineId}}", "quantity": "96"}, {"receiptLineId": "{{lineB1}}", "invoiceLineId": "{{invoiceLineId}}", "quantity": "2"}, {"receiptLineId": "{{lineB2}}", "invoiceLineId": "{{invoiceLineId}}", "quantity": "2"}]})
request("Assess standalone matching", "POST", "/api/procurement/invoices/{{invoiceId}}/assess", {"expectedVersion": 2, "evidenceReference": "local-assessment"}, script=capture("assessmentId"))
request("Maker cannot approve standalone match", "POST", "/api/procurement/invoices/{{invoiceId}}/assessments/{{assessmentId}}/approve-local", {"expectedVersion": 3, "evidenceReference": "self"}, expected=403)
login("reviewer")
request("Read standalone assessment for review", "GET", "/api/procurement/invoices/{{invoiceId}}/assessments", script=['pm.test("Matched assessment", () => pm.expect(pm.response.json()[0].status).to.eql("MATCHED"));'])
request("Independent standalone matching review", "POST", "/api/procurement/invoices/{{invoiceId}}/assessments/{{assessmentId}}/approve-local", {"expectedVersion": 3, "evidenceReference": "independent-original-document-review"})
request("Local review does not forge Finance", "GET", "/api/procurement/invoices/{{invoiceId}}", script=['pm.test("No Finance projection", () => pm.expect(pm.response.json().financeStatus).to.eql(null));'])
login("buyer")
request("Close independently reviewed standalone PO", "POST", "/api/procurement/orders/{{orderId}}/close", {"expectedVersion": 9, "reason": "Procurement local obligation complete", "evidenceReference": "independent-matching-review"})
request("Closed state persists", "GET", "/api/procurement/orders/{{orderId}}", script=['pm.test("PO closed", () => pm.expect(pm.response.json().status).to.eql("Closed"));'])
request("Logout", "POST", "/api/auth/logout", {}, expected=204)
request("Access revoked after logout", "GET", "/api/procurement/orders?legalEntityId={{entity}}", expected=401)

collection = {"info": {"name": "Procurement core acceptance", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json"}, "variable": [{"key": "baseUrl", "value": "http://localhost:5111"}, {"key": "entity", "value": "LE-01"}, {"key": "warehouse", "value": "WH"}], "event": [{"listen": "prerequest", "script": {"type": "text/javascript", "exec": ['if (!pm.collectionVariables.get("runId")) { pm.collectionVariables.set("runId", "UAT-" + Date.now()); const d = new Date(); d.setUTCMonth(d.getUTCMonth() + 1); pm.collectionVariables.set("needBy", d.toISOString()); pm.collectionVariables.set("rfqDue", new Date(Date.now() + 7 * 86400000).toISOString()); pm.collectionVariables.set("quoteValid", new Date(Date.now() + 14 * 86400000).toISOString()); pm.collectionVariables.set("period", d.toISOString().slice(0, 7)); }']}}], "item": items}
environment = {"name": "Procurement local (fill credentials)", "values": [{"key": key, "value": value, "enabled": True, "type": "secret" if "Password" in key else "default"} for key, value in {"baseUrl": "http://localhost:5111", "adminUser": "admin", "adminPassword": "", "buyerUser": "buyer", "buyerPassword": "", "reviewerUser": "reviewer", "reviewerPassword": ""}.items()]}
destination = Path(__file__).resolve().parents[1] / "docs" / "postman"
destination.mkdir(parents=True, exist_ok=True)
(destination / "procurement.collection.json").write_text(json.dumps(collection, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
(destination / "local.environment.example.json").write_text(json.dumps(environment, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print(f"Generated {len(items)} requests in {destination}")
