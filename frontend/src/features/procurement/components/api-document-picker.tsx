"use client";

import { useState } from "react";
import { listOrders, getOrder, type OrderDetail } from "@/lib/procurement-api/orders";
import { listReceipts, getReceipt, type ReceiptDetail } from "@/lib/procurement-api/receipt-queries";
import { ProcurementApiError } from "@/lib/procurement-api/client";

const control = "h-10 rounded-lg border border-line bg-white px-3 text-sm disabled:opacity-50";
type Row = { id: string; label: string; status: string };
type Props = { entity: string; disabled?: boolean; label: string } & ({ kind: "order"; onSelected: (value: OrderDetail) => Promise<void> | void } | { kind: "receipt"; purchaseOrderId: string; onSelected: (value: ReceiptDetail) => Promise<void> | void });

export function ApiDocumentPicker(props: Props) {
  const [rows, setRows] = useState<Row[] | null>(null); const [page, setPage] = useState(1); const [total, setTotal] = useState(0); const [search, setSearch] = useState(""); const [appliedSearch, setAppliedSearch] = useState(""); const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  async function run(action: () => Promise<void>) { setBusy(true); setError(""); try { await action(); } catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : failure instanceof Error ? failure.message : "Không tải được chứng từ."); } finally { setBusy(false); } }
  async function load(next: number, term = appliedSearch) {
    await run(async () => {
      if (props.kind === "order") { const result = await listOrders(props.entity.trim(), next, term); setRows(result.items.map(row => ({ id: row.id, label: `${row.code} · ${row.warehouseId} · ${row.currency}`, status: row.status }))); setTotal(result.total); }
      else { const result = await listReceipts(props.entity.trim(), next, props.purchaseOrderId); setRows(result.items.map(row => ({ id: row.id, label: `${row.grnId} / ${row.qcId}`, status: row.status }))); setTotal(result.total); }
      setPage(next); setAppliedSearch(term);
    });
  }
  const locked = busy || props.disabled;
  return <section className="mt-3 rounded-lg border border-line p-3"><h3 className="text-sm font-semibold">{props.label}</h3><div className="mt-2 flex flex-wrap gap-2">
    {props.kind === "order" && <input aria-label={`Tìm ${props.label}`} placeholder="Tìm mã PO" value={search} disabled={locked} onChange={event => setSearch(event.target.value)} className={`min-w-48 flex-1 ${control}`} />}
    <button type="button" disabled={locked} onClick={() => void load(1, search)} className={control}>Tải {props.kind === "order" ? "PO" : "phiếu nhận"}</button></div>
    {error && <p role="alert" className="mt-2 text-sm text-rose-700">{error}</p>}
    {rows && <><ul className="mt-3 divide-y divide-line">{rows.map(row => <li key={row.id}><button type="button" disabled={locked} onClick={() => void run(async () => { if (props.kind === "order") await props.onSelected(await getOrder(row.id)); else await props.onSelected(await getReceipt(row.id)); })} className="flex w-full flex-wrap items-center justify-between gap-2 py-3 text-left text-sm disabled:opacity-50"><span className="font-medium text-brand-700">{row.label}</span><span className="text-xs text-muted">{row.status} · Chọn</span></button></li>)}</ul>{rows.length === 0 && <p className="mt-3 text-sm text-muted">Không có chứng từ trong phạm vi được cấp.</p>}<div className="mt-3 flex items-center gap-3"><button type="button" disabled={locked || page === 1} onClick={() => void load(page - 1)} className={control}>Trước</button><span className="text-xs">Trang {page} · {total} chứng từ</span><button type="button" disabled={locked || page * 20 >= total} onClick={() => void load(page + 1)} className={control}>Sau</button></div></>}
  </section>;
}
