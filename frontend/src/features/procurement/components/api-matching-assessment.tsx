"use client";

import { useState } from "react";
import { procurementFetch, ProcurementApiError } from "@/lib/procurement-api/client";
import { getCurrentActor, type CurrentActor } from "@/lib/procurement-api/auth";
import { type InvoiceDetail } from "@/lib/procurement-api/invoices";

type Assessment = { id: string; invoiceVersion: number; status: string; reasonCode: string; evidenceReference: string; createdBy: string; recordedAtUtc: string; approval: { approvedBy: string; evidenceReference: string; invoiceVersion: number; recordedAtUtc: string } | null };
const control = "h-10 rounded-lg border border-line bg-white px-3 text-sm disabled:opacity-50";
export function ApiMatchingAssessment({ invoice, canWrite, onUpdated }: { invoice: InvoiceDetail; canWrite: boolean; onUpdated: () => Promise<void> }) {
  const [rows, setRows] = useState<Assessment[]>([]);
  const [actor, setActor] = useState<CurrentActor | null>(null);
  const [evidence, setEvidence] = useState(""); const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  async function run(action: () => Promise<void>) {
    setBusy(true); setError("");
    try { await action(); }
    catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : "Không kết nối được API."); }
    finally { setBusy(false); }
  }
  async function load() {
    setActor(await getCurrentActor());
    setRows(await procurementFetch<Assessment[]>(`/invoices/${invoice.id}/assessments`));
  }
  return <section className="mt-5 rounded-lg border border-line p-4">
    <div className="flex flex-wrap items-center justify-between gap-3"><h3 className="text-sm font-bold">Đánh giá và duyệt đối chiếu nội bộ</h3><button disabled={busy} className={control} onClick={() => void run(load)}>Tải lịch sử đánh giá</button></div>
    <p className="mt-3 text-sm text-muted">HOLD mở ngoại lệ. Standalone có thể duyệt đối chiếu bởi người khác người lập hóa đơn và lập đánh giá để hoàn tất hồ sơ Procurement. Quyết định này không tạo thanh toán hay trạng thái Finance; không ghi đè quyết định Finance đã nhận.</p>
    {error && <p role="alert" className="mt-3 text-sm text-rose-700">{error}</p>}
    {(canWrite || actor?.roles.includes("Approver")) && <label className="mt-3 block text-sm">Bằng chứng đánh giá / duyệt độc lập<input required disabled={busy} aria-label="Evidence đối chiếu" placeholder="Tham chiếu kiểm tra PO / receipt / invoice" value={evidence} onChange={event => setEvidence(event.target.value)} className={`mt-1 w-full ${control}`} /></label>}
    {canWrite && <button disabled={busy || !evidence.trim()} className={`mt-3 ${control}`} onClick={() => void run(async () => { await procurementFetch(`/invoices/${invoice.id}/assess`, { method: "POST", body: JSON.stringify({ expectedVersion: invoice.version, evidenceReference: evidence }) }); await load(); await onUpdated(); })}>Lưu đánh giá và mở ngoại lệ nếu lệch</button>}
    {rows.map(row => <article key={row.id} className="mt-3 rounded-lg bg-slate-50 p-3 text-sm">
      <p>{row.status} · {row.reasonCode} · Invoice v{row.invoiceVersion} · {row.createdBy} · {row.evidenceReference}</p>
      {row.approval && <p className="mt-2 text-emerald-700">Đã duyệt nội bộ: {row.approval.approvedBy} · Invoice v{row.approval.invoiceVersion} · {row.approval.evidenceReference}</p>}
      {!row.approval && row.status === "MATCHED" && actor?.roles.includes("Approver") && row.createdBy !== actor.userId && <button disabled={busy || !evidence.trim() || invoice.version !== row.invoiceVersion + 1 || invoice.financeStatus !== null} className={`mt-3 ${control}`} onClick={() => void run(async () => { await procurementFetch(`/invoices/${invoice.id}/assessments/${row.id}/approve-local`, { method: "POST", body: JSON.stringify({ expectedVersion: invoice.version, evidenceReference: evidence }) }); await load(); await onUpdated(); })}>Duyệt đối chiếu nội bộ độc lập</button>}
    </article>)}
  </section>;
}
