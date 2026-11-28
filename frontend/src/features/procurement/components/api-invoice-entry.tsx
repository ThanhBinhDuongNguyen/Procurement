"use client";

import { useState } from "react";
import { getOrder, listOrders, type OrderDetail, type OrderRow } from "@/lib/procurement-api/orders";
import { recordInvoice } from "@/lib/procurement-api/invoices";
import { ProcurementApiError } from "@/lib/procurement-api/client";
import { isPositiveDecimal } from "@/utils/decimal";

const control = "h-10 rounded-lg border border-line bg-white px-3 text-sm disabled:opacity-50";
type Draft = { key: number; purchaseOrderLineId: string; quantity: string; unitPriceMinor: string };
export function ApiInvoiceEntry({ entity, onSaved }: { entity: string; onSaved: (id: string) => Promise<void> }) {
  const [orders, setOrders] = useState<OrderRow[]>([]); const [page, setPage] = useState(0); const [total, setTotal] = useState(0);
  const [order, setOrder] = useState<OrderDetail | null>(null); const [lines, setLines] = useState<Draft[]>([]); const [sequence, setSequence] = useState(0);
  const [number, setNumber] = useState(""); const [evidence, setEvidence] = useState(""); const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  async function run(action: () => Promise<void>) { setBusy(true); setError(""); try { await action(); } catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : failure instanceof Error ? failure.message : "Không kết nối được API."); } finally { setBusy(false); } }
  function update(key: number, patch: Partial<Draft>) { setLines(current => current.map(line => line.key === key ? { ...line, ...patch } : line)); }
  return <section className="mt-5 rounded-xl border border-line bg-white p-5"><h2 className="font-bold">Ghi nhận hóa đơn nhiều dòng</h2>
    <p className="mt-2 text-sm text-muted">Các dòng thuộc cùng PO, nhà cung cấp và tiền tệ. Đơn giá minor được gửi nguyên chuỗi, không chuyển qua số thực.</p>
    <button disabled={busy || page > 0 && orders.length >= total} className={`mt-3 ${control}`} onClick={() => void run(async () => { const result = await listOrders(entity, page + 1); setOrders(current => [...current, ...result.items.filter(item => !current.some(row => row.id === item.id))]); setPage(result.page); setTotal(result.total); })}>{page === 0 ? "Tải PO" : `Tải thêm PO (${orders.length}/${total})`}</button>
    {error && <p role="alert" className="mt-3 text-sm text-rose-700">{error}</p>}
    <form className="mt-3" onSubmit={event => { event.preventDefault(); void run(async () => {
      if (!order || lines.length === 0) throw new Error("Chọn PO và thêm ít nhất một dòng hóa đơn.");
      for (const line of lines) if (!line.purchaseOrderLineId || !isPositiveDecimal(line.quantity) || !/^\d+$/.test(line.unitPriceMinor) || BigInt(line.unitPriceMinor) > BigInt("9223372036854775807")) throw new Error("Mỗi dòng cần dòng PO, số lượng dương và đơn giá minor nguyên không vượt Int64.");
      const result = await recordInvoice({ legalEntityId: entity, purchaseOrderId: order.id, invoiceNumber: number, evidenceReference: evidence, lines: lines.map(line => ({ purchaseOrderLineId: line.purchaseOrderLineId, quantity: line.quantity, unitPriceMinor: line.unitPriceMinor })) });
      setLines([]); setNumber(""); setEvidence(""); await onSaved(result.id);
    }); }}>
      <div className="grid gap-3 md:grid-cols-3"><label className="text-sm">PO<select required disabled={busy} value={order?.id ?? ""} onChange={event => { const id = event.target.value; setOrder(null); setLines([]); if (id) void run(async () => { const value = await getOrder(id); setOrder(value); setLines([{ key: sequence, purchaseOrderLineId: value.lines[0]?.id ?? "", quantity: "1", unitPriceMinor: value.lines[0]?.unitPriceMinor ?? "0" }]); setSequence(sequence + 1); }); }} className={`mt-1 w-full ${control}`}><option value="">Chọn PO</option>{orders.filter(row => !["Draft", "Cancelled", "Closed"].includes(row.status)).map(row => <option key={row.id} value={row.id}>{row.code} · {row.currency}</option>)}</select></label>
      <label className="text-sm">Số hóa đơn<input required disabled={busy} value={number} onChange={event => setNumber(event.target.value)} className={`mt-1 w-full ${control}`} /></label><label className="text-sm">Evidence hóa đơn<input required disabled={busy} value={evidence} onChange={event => setEvidence(event.target.value)} className={`mt-1 w-full ${control}`} /></label></div>
      {lines.map((line, index) => <fieldset key={line.key} disabled={busy} className="mt-4 rounded-lg border border-line p-3"><legend className="px-1 text-sm font-semibold">Dòng {index + 1}</legend><div className="grid gap-3 md:grid-cols-3"><label className="text-sm">Dòng PO<select required value={line.purchaseOrderLineId} onChange={event => { const source = order?.lines.find(value => value.id === event.target.value); update(line.key, { purchaseOrderLineId: event.target.value, unitPriceMinor: source?.unitPriceMinor ?? "0" }); }} className={`mt-1 w-full ${control}`}><option value="">Chọn dòng</option>{order?.lines.map(source => <option key={source.id} value={source.id}>{source.skuId} · QC đạt ròng {source.netAcceptedQuantity} {source.uom}</option>)}</select></label><label className="text-sm">Số lượng<input required value={line.quantity} onChange={event => update(line.key, { quantity: event.target.value })} className={`mt-1 w-full ${control}`} /></label><label className="text-sm">Đơn giá minor<input required inputMode="numeric" value={line.unitPriceMinor} onChange={event => update(line.key, { unitPriceMinor: event.target.value })} className={`mt-1 w-full ${control}`} /></label></div><button type="button" className="mt-3 text-sm text-rose-700 underline" onClick={() => setLines(current => current.filter(value => value.key !== line.key))}>Xóa dòng {index + 1}</button></fieldset>)}
      <div className="mt-4 flex flex-wrap gap-3"><button type="button" disabled={busy || !order} className={control} onClick={() => { setLines(current => [...current, { key: sequence, purchaseOrderLineId: "", quantity: "1", unitPriceMinor: "0" }]); setSequence(value => value + 1); }}>Thêm dòng hóa đơn</button><button disabled={busy || !order || lines.length === 0} className={control}>Ghi nhận hóa đơn</button></div>
    </form>
  </section>;
}
