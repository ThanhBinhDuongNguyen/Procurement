"use client";

import { useState } from "react";
import { getCurrentActor } from "@/lib/procurement-api/auth";
import { getOrder } from "@/lib/procurement-api/orders";
import { procurementFetch, ProcurementApiError } from "@/lib/procurement-api/client";
import type { ReceiptDetail } from "@/lib/procurement-api/receipt-queries";

type Defect = { receiptLineId: string; rejectedQuantity: string; returnedRejectedQuantity: string; superseded: boolean; status: string; evidence: { reasonCode: string; disposition: string; evidenceReference: string; recordedBy: string } | null };
const control = "h-10 rounded-lg border border-line bg-white px-3 text-sm disabled:opacity-50";
const labels: Record<string, string> = { Returned: "Đã giao trả", AwaitingDisposition: "Chưa phân loại xử lý", AwaitingReturn: "Chờ giao trả NCC", Quarantined: "Đã có bằng chứng cách ly" };
export function ApiReceiptDefects({ receipt }: { receipt: ReceiptDetail }) {
  const [rows, setRows] = useState<Defect[] | null>(null); const [version, setVersion] = useState(0); const [canRecord, setCanRecord] = useState(false);
  const [reason, setReason] = useState(""); const [evidence, setEvidence] = useState(""); const [disposition, setDisposition] = useState("Quarantine"); const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  async function run(action: () => Promise<void>) { setBusy(true); setError(""); try { await action(); } catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : "Không lưu được xử lý QC lỗi."); } finally { setBusy(false); } }
  async function load() { setCanRecord((await getCurrentActor()).roles.includes("WarehouseQc")); setVersion((await getOrder(receipt.purchaseOrderId)).version); setRows(await procurementFetch<Defect[]>(`/receipts/${receipt.id}/defect-dispositions`)); }
  if (!receipt.lines.some(line => line.rejectedQty !== "0")) return null;
  return <section className="mt-5 rounded-xl border border-line bg-white p-5"><h3 className="font-bold">Nguyên nhân và xử lý QC lỗi</h3><p className="mt-2 text-sm text-muted">Ghi nhận bằng chứng cách ly hoặc yêu cầu trả NCC. Lựa chọn trả NCC chưa chứng minh đã giao trả và không thay đổi tồn kho.</p><button disabled={busy} className={`mt-3 ${control}`} onClick={() => void run(load)}>Tải hồ sơ QC lỗi</button>
    {error && <p role="alert" className="mt-3 text-sm text-rose-700">{error}</p>}
    {canRecord && <div className="mt-3 grid gap-3 md:grid-cols-3"><label className="text-sm">Mã nguyên nhân<input value={reason} onChange={event => setReason(event.target.value)} className={`mt-1 w-full ${control}`} /></label><label className="text-sm">Hướng xử lý<select value={disposition} onChange={event => setDisposition(event.target.value)} className={`mt-1 w-full ${control}`}><option value="Quarantine">Cách ly có bằng chứng</option><option value="ReturnToSupplier">Chờ trả nhà cung cấp</option></select></label><label className="text-sm">Bằng chứng xử lý<input value={evidence} onChange={event => setEvidence(event.target.value)} className={`mt-1 w-full ${control}`} /></label></div>}
    {rows?.map(row => <div key={row.receiptLineId} className="mt-3 rounded-lg bg-slate-50 p-3 text-sm"><p>{receipt.lines.find(line => line.id === row.receiptLineId)?.skuId} · Lỗi {row.rejectedQuantity} · Đã trả {row.returnedRejectedQuantity} · {labels[row.status] ?? row.status}</p>{row.evidence && <p className="mt-2 break-all">{row.evidence.reasonCode} · {row.evidence.evidenceReference} · {row.evidence.recordedBy}</p>}{canRecord && !row.evidence && !row.superseded && receipt.status === "QcConfirmed" && <button disabled={busy || !reason.trim() || !evidence.trim()} className={`mt-3 ${control}`} onClick={() => void run(async () => { await procurementFetch(`/receipts/${receipt.id}/defect-dispositions`, { method: "POST", body: JSON.stringify({ expectedOrderVersion: version, receiptLineId: row.receiptLineId, reasonCode: reason, disposition, evidenceReference: evidence }) }); await load(); })}>Ghi nhận xử lý dòng này</button>}</div>)}
  </section>;
}
