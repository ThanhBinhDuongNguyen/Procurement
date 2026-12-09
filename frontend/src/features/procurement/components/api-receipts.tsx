"use client";

import { useProcurementScope } from "../hooks/use-procurement-scope";

import { useRef, useState } from "react";
import { DocumentDialog } from "./document-dialog";
import { getReceipt, listReceipts, type ReceiptDetail, type ReceiptRow } from "@/lib/procurement-api/receipt-queries";
import { ProcurementApiError } from "@/lib/procurement-api/client";
import { ApiReceiptEntry } from "./api-receipt-entry";
import { ApiReceiptCorrections } from "./api-receipt-corrections";
import { ApiReceiptDefects } from "./api-receipt-defects";
import { ApiReceiptSerialHistory } from "./api-receipt-serial-history";

const control = "h-10 rounded-lg border border-line bg-white px-3 text-sm disabled:opacity-50";
export function ApiReceipts() {
  const { entity, setEntity, activateScope } = useProcurementScope(() => load(1)); const [page, setPage] = useState(1); const [total, setTotal] = useState(0);
  const [rows, setRows] = useState<ReceiptRow[] | null>(null); const [detail, setDetail] = useState<ReceiptDetail | null>(null);
  const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  const detailTrigger = useRef<HTMLButtonElement | null>(null);
  function closeDetail() { setDetail(null); setError(""); }
  async function refreshDetail(id: string) {
    const [result, updated] = await Promise.all([listReceipts(entity.trim(), page), getReceipt(id)]);
    setRows(result.items); setTotal(result.total); setPage(result.page);
    setDetail(current => current?.id === id ? updated : current);
  }
  async function run(action: () => Promise<void>) {
    setBusy(true); setError("");
    try { await action(); } catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : "Không kết nối được Procurement API."); }
    finally { setBusy(false); }
  }
  async function load(next: number) { await run(async () => { const result = await listReceipts(entity.trim(), next); setRows(result.items); setTotal(result.total); setPage(result.page); setDetail(null); }); }
  return <section className="px-5 py-7 sm:px-8 lg:px-11"><h1 className="text-2xl font-bold">Phiếu nhận hàng</h1><p className="mt-2 text-sm text-muted">Chứng từ nhận/QC đã được lưu trên hệ thống.</p>
    <form className="mt-5 flex flex-wrap items-end gap-3" onSubmit={event => { event.preventDefault(); if (activateScope()) return; void load(1); }}><label className="text-sm">Pháp nhân<input required disabled={busy} value={entity} onChange={event => { setEntity(event.target.value); setRows(null); setDetail(null); }} className={`mt-1 block ${control}`} /></label><button disabled={busy} className={control}>{busy ? "Đang tải…" : "Tải danh sách"}</button></form>
    {!detail && error && <p role="alert" className="mt-4 rounded-lg bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}
    <ApiReceiptEntry key={entity} entity={entity} onSaved={() => load(1)} />
    {rows && <><div className="mt-5 overflow-x-auto rounded-xl border border-line bg-white"><table className="w-full min-w-[600px] text-left text-sm"><thead><tr>{["GRN", "QC", "Trạng thái", "Số dòng"].map(header => <th key={header} className="p-3">{header}</th>)}</tr></thead><tbody>{rows.map(row => <tr key={row.id} className="border-t border-line"><td className="p-3"><button disabled={busy} className="font-semibold text-brand-700 underline" onClick={event => { detailTrigger.current = event.currentTarget; void run(async () => setDetail(await getReceipt(row.id))); }}>{row.grnId}</button></td><td className="p-3">{row.qcId}</td><td className="p-3">{row.status === "QcConfirmed" ? "Đã xác nhận QC" : row.status}</td><td className="p-3">{row.lineCount}</td></tr>)}</tbody></table>{rows.length === 0 && <p className="p-4 text-sm text-muted">Chưa có phiếu nhận trong phạm vi này.</p>}</div><div className="mt-3 flex items-center gap-3"><button disabled={busy || page === 1} className={control} onClick={() => void load(page - 1)}>Trước</button><span className="text-sm">Trang {page} · {total} phiếu</span><button disabled={busy || page * 20 >= total} className={control} onClick={() => void load(page + 1)}>Sau</button></div></>}
    <DocumentDialog open={detail !== null} title={detail ? `${detail.grnId} · ${detail.qcId}` : ""} subtitle={detail ? `PO ${detail.poCode} · Kho ${detail.warehouseId}` : ""} busy={busy} returnFocusRef={detailTrigger} onClose={closeDetail}>
      {detail && <section className="pt-5">{error && <p role="alert" className="mt-4 rounded-lg bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}<p className="select-all break-all text-xs text-muted">ID server: {detail.id}</p><div className="mt-4 overflow-x-auto"><table className="w-full min-w-[700px] text-left text-sm"><thead><tr>{["SKU", "UOM", "Đếm", "QC đạt", "QC lỗi", "Evidence", "Serial"].map(header => <th key={header} className="p-3">{header}</th>)}</tr></thead><tbody>{detail.lines.map(line => <tr key={line.id} className="border-t border-line"><td className="p-3">{line.skuId}</td><td className="p-3">{line.uom}</td><td className="p-3">{line.countedQty}</td><td className="p-3 text-emerald-700">{line.acceptedQty}</td><td className="p-3 text-rose-700">{line.rejectedQty}</td><td className="max-w-64 break-words p-3">{line.evidenceReference ?? "—"}</td><td className="p-3">{line.serials.join(", ") || "—"}</td></tr>)}</tbody></table></div><ApiReceiptSerialHistory receipt={detail} /><ApiReceiptDefects key={detail.id} receipt={detail} /><div className="rounded-xl border border-line bg-white p-5"><ApiReceiptCorrections key={detail.id} receipt={detail} onUpdated={() => refreshDetail(detail.id)} /></div>
      </section>}
    </DocumentDialog>
  </section>;
}
