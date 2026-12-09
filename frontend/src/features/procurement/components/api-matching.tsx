"use client";

import { useProcurementScope } from "../hooks/use-procurement-scope";

import { ApiDocumentPicker } from "./api-document-picker";
import { useRef, useState } from "react";
import { DocumentDialog } from "./document-dialog";
import { ApiInvoiceEntry } from "./api-invoice-entry";
import { ApiInvoiceReallocation } from "./api-invoice-reallocation";
import { ApiMatchingAssessment } from "./api-matching-assessment";
import { getCurrentActor } from "@/lib/procurement-api/auth";
import { ProcurementApiError } from "@/lib/procurement-api/client";
import { type ReceiptDetail } from "@/lib/procurement-api/receipt-queries";
import { listInvoices, getInvoice, allocateInvoice, previewMatching, type InvoiceRow, type InvoiceDetail, type MatchingPreview } from "@/lib/procurement-api/invoices";

const control = "h-10 rounded-lg border border-line bg-white px-3 text-sm disabled:opacity-50";
export function ApiMatching() {
  const { entity, setEntity, activateScope } = useProcurementScope(() => run(async () => { const actor = await getCurrentActor(); setCanWrite(actor.roles.includes("Ap")); setRows(await listInvoices(entity.trim())); setDetail(null); })); const [canWrite, setCanWrite] = useState(false); const [rows, setRows] = useState<InvoiceRow[] | null>(null);
  const [detail, setDetail] = useState<InvoiceDetail | null>(null); const [preview, setPreview] = useState<MatchingPreview | null>(null);
  const [receipt, setReceipt] = useState<ReceiptDetail | null>(null); const [receiptLine, setReceiptLine] = useState(""); const [invoiceLine, setInvoiceLine] = useState(""); const [allocationQty, setAllocationQty] = useState("1");
  const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  const detailTrigger = useRef<HTMLButtonElement | null>(null);
  function closeDetail() { setDetail(null); setPreview(null); setReceipt(null); setReceiptLine(""); setInvoiceLine(""); setError(""); }
  async function run(action: () => Promise<void>) { setBusy(true); setError(""); try { await action(); } catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : failure instanceof Error ? failure.message : "Không kết nối được API."); } finally { setBusy(false); } }
  async function select(id: string, openDetail = false) { const [updated, comparison] = await Promise.all([getInvoice(id), previewMatching(id)]); setDetail(current => openDetail || current?.id === id ? updated : current); setPreview(comparison); setReceipt(null); setReceiptLine(""); setInvoiceLine(""); }
  return <section className="px-5 py-7 sm:px-8 lg:px-11"><h1 className="text-2xl font-bold">Hóa đơn & đối chiếu</h1><p className="mt-2 text-sm text-muted">Phân bổ phần QC đạt vào hóa đơn. Kết quả local là evidence; quyết định Finance được hiển thị riêng.</p>
    <form className="mt-5 flex flex-wrap items-end gap-3" onSubmit={event => { event.preventDefault(); if (activateScope()) return; void run(async () => { const actor = await getCurrentActor(); setCanWrite(actor.roles.includes("Ap")); setRows(await listInvoices(entity.trim())); setDetail(null); }); }}><label className="text-sm">Pháp nhân<input required disabled={busy} value={entity} onChange={event => { setEntity(event.target.value); setRows(null); setDetail(null); setCanWrite(false); }} className={`mt-1 block ${control}`} /></label><button disabled={busy} className={control}>Tải danh sách</button></form>
    {!detail && error && <p role="alert" className="mt-4 rounded-lg bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}
    {canWrite && <ApiInvoiceEntry key={entity.trim()} entity={entity.trim()} onSaved={async id => { setRows(await listInvoices(entity.trim())); await select(id, true); }} />}
    {rows && <div className="mt-5 rounded-xl border border-line bg-white p-4"><h2 className="font-bold">Hóa đơn đã ghi nhận</h2>{rows.map(row => <button key={row.id} disabled={busy} className={`mr-3 mt-3 ${control}`} onClick={event => { detailTrigger.current = event.currentTarget; void run(() => select(row.id, true)); }}>{row.invoiceNumber} · {row.currency} · v{row.version}</button>)}{rows.length === 0 && <p className="mt-3 text-sm text-muted">Chưa có hóa đơn.</p>}</div>}
    <DocumentDialog open={detail !== null} title={detail?.invoiceNumber ?? ""} subtitle={detail ? `${detail.currency} · v${detail.version}` : ""} busy={busy} returnFocusRef={detailTrigger} onClose={closeDetail}>
      {detail && <section className="pt-5">{error && <p role="alert" className="mt-4 rounded-lg bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}<p className="mt-3 text-sm">Đối chiếu local: <b>{preview?.status}</b> · Authority: {preview?.authority}</p>{preview && <p className="mt-2 text-sm text-muted">Dung sai v{preview.policyVersion} · Đơn giá {preview.unitPriceBasisPoints} bps · Tổng chênh lệch {preview.varianceMinor}/{preview.invoiceVarianceLimitMinor} {detail.currency} minor</p>}<p className="mt-2 text-sm">Finance: {detail.financeStatus ? `${detail.financeStatus} · v${detail.financeVersion}` : "Chưa nhận quyết định H10"}</p><div className="mt-4 overflow-x-auto"><table className="w-full min-w-[600px] text-left text-sm"><thead><tr>{["Dòng hóa đơn", "SL hóa đơn", "Đã phân bổ", "Đơn giá minor", "Local"].map(header => <th key={header} className="p-3">{header}</th>)}</tr></thead><tbody>{detail.lines.map((line, index) => <tr key={line.id} className="border-t border-line"><td className="p-3">{index + 1}</td><td className="p-3">{line.quantity}</td><td className="p-3">{line.allocatedQty}</td><td className="p-3">{line.unitPriceMinor}</td><td className="p-3">{preview?.lines.find(x => x.invoiceLineId === line.id)?.status}</td></tr>)}</tbody></table></div>
      {canWrite && <><ApiDocumentPicker kind="receipt" key={detail.purchaseOrderId} entity={entity} purchaseOrderId={detail.purchaseOrderId} label="Phiếu nhận phân bổ hóa đơn" disabled={busy} onSelected={value => { setReceipt(value); setReceiptLine(""); }} />{receipt && <form className="mt-4 flex flex-wrap gap-3" onSubmit={event => { event.preventDefault(); void run(async () => { await allocateInvoice(detail.id, detail.version, receiptLine, invoiceLine, allocationQty); await select(detail.id); }); }}><select required aria-label="Dòng receipt" value={receiptLine} onChange={event => setReceiptLine(event.target.value)} className={control}><option value="">Chọn dòng {receipt.grnId}</option>{receipt.lines.map(line => <option key={line.id} value={line.id}>{line.skuId} · QC đạt {line.acceptedQty}</option>)}</select><select required aria-label="Dòng invoice" value={invoiceLine} onChange={event => setInvoiceLine(event.target.value)} className={control}><option value="">Chọn dòng hóa đơn</option>{detail.lines.map((line, index) => <option key={line.id} value={line.id}>Dòng {index + 1} · SL {line.quantity}</option>)}</select><input required aria-label="SL phân bổ" value={allocationQty} onChange={event => setAllocationQty(event.target.value)} className={control} /><button disabled={busy} className={control}>Phân bổ QC đạt</button></form>}</>}
      {canWrite && <ApiInvoiceReallocation key={`${detail.id}:${detail.version}`} invoice={detail} onUpdated={() => select(detail.id)} />}
      <ApiMatchingAssessment key={detail.id} invoice={detail} canWrite={canWrite} onUpdated={() => select(detail.id)} />
      <p className="mt-4 text-xs text-muted">Server chặn tái sử dụng lượng GRN và kiểm tra dòng PO tương ứng.</p>
      </section>}
    </DocumentDialog>
  </section>;
}
