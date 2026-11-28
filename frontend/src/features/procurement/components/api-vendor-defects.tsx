"use client";

import { useState } from "react";
import Link from "next/link";
import { listVendorDefects, type VendorDefectRow } from "@/lib/procurement-api/claims";
import { ProcurementApiError } from "@/lib/procurement-api/client";

const labels: Record<string, string> = { WaitingEvidence: "Chờ mapping WMS", RecordedNonVendor: "Ghi nhận lỗi ngoài NCC", OpenVendorClaim: "Chờ xử lý với NCC", FinanciallySettledPendingReview: "Đã ghi có · chờ duyệt bằng chứng", ResolvedByCredit: "Đã xử lý bằng ghi có" };

export function ApiVendorDefects({ legalEntityId }: { legalEntityId: string }) {
  const [rows, setRows] = useState<VendorDefectRow[]>([]);
  const [busy, setBusy] = useState(false);
  const [loaded, setLoaded] = useState(false);
  const [error, setError] = useState("");
  async function load() {
    setBusy(true); setError("");
    try { setRows(await listVendorDefects(legalEntityId)); setLoaded(true); }
    catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : "Không tải được hồ sơ WMS."); }
    finally { setBusy(false); }
  }
  return <section className="mt-5 rounded-xl border border-line bg-white p-5">
    <div className="flex flex-wrap items-center justify-between gap-3"><h2 className="font-bold">Hồ sơ lỗi nhà cung cấp từ WMS</h2><button disabled={busy} onClick={() => void load()} className="rounded-lg border border-line px-4 py-2 text-sm disabled:opacity-50">{busy ? "Đang tải…" : "Tải hồ sơ WMS"}</button></div>
    <p className="mt-2 text-sm text-muted">Mapping xác định chứng từ nguồn. Việc đóng nghĩa vụ cần bằng chứng xử lý; ghi có do Finance xác nhận và bằng chứng mapping cần người duyệt độc lập.</p>
    {error && <p role="alert" className="mt-3 text-sm text-rose-700">{error}</p>}
    {loaded && rows.length === 0 && <p className="mt-3 text-sm text-muted">Chưa nhận hồ sơ từ WMS.</p>}
    {rows.map(row => <article key={row.id} className="mt-4 rounded-lg border border-line p-4 text-sm">
      <div className="flex flex-wrap justify-between gap-2"><h3 className="font-semibold">{row.rmaId} · QC {row.qcId}</h3><span className="rounded-full bg-violet-50 px-3 py-1 text-violet-700">{labels[row.status] ?? row.status}</span></div>
      <p className="mt-2">Số lượng: {row.quantity} · {row.purchaseOrderId ? <Link className="text-primary underline" href={`/procurement/orders/${row.purchaseOrderId}`}>{row.purchaseOrderCode}</Link> : "Chưa liên kết PO"}{row.warehouseId && ` · Kho ${row.warehouseId}`}</p>
      {row.purchaseOrderId && <p className="mt-2">Giá trị nghĩa vụ: {row.obligationMinor} · Đã ghi có: {row.appliedMinor} ({row.currency}, đơn vị tiền nhỏ nhất)</p>}
      <p className="mt-2 break-all text-muted">Bằng chứng gốc: {row.evidenceReference} · Sự kiện: {new Date(row.occurredAtUtc).toLocaleString("vi-VN")}</p>
      {row.mapping && <p className="mt-2 break-all">Mapping: {row.mapping.evidenceReference} · Nguồn {row.mapping.mappedBy} · {row.mapping.id}</p>}
      {row.credits.map(credit => <p key={credit.id} className="mt-2">Ghi có {credit.memoId}: {credit.amountMinor} {row.currency} · Payable {credit.payableEvidenceId}</p>)}
      {row.exceptions.map(item => <p key={item.id} className="mt-2 break-all">Hồ sơ ngoại lệ: {item.id} · {item.status} · v{item.version}</p>)}
    </article>)}
  </section>;
}
