"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { ProcurementApiError } from "@/lib/procurement-api/client";
import { getOrder } from "@/lib/procurement-api/orders";
import { getRequest } from "@/lib/procurement-api/requests";
import { getReceipt } from "@/lib/procurement-api/receipt-queries";

type Detail = { code: string; status: string; scope: string; warehouse?: string; lines: { id: string; sku: string; uom: string; quantity: string; accepted?: string; rejected?: string }[] };
export function ApiResourceDetail({ kind, id }: { kind: "orders" | "requests" | "receipts"; id: string }) {
  const [detail, setDetail] = useState<Detail | null>(null); const [error, setError] = useState(""); const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    let active = true;
    async function load(): Promise<Detail> {
      if (kind === "orders") { const value = await getOrder(id); return { code: value.code, status: value.status, scope: value.legalEntityId, warehouse: value.warehouseId, lines: value.lines.map(line => ({ id: line.id, sku: line.skuId, uom: line.uom, quantity: line.orderedQuantity, accepted: line.acceptedQuantity, rejected: line.rejectedQuantity })) }; }
      if (kind === "requests") { const value = await getRequest(id); return { code: value.code, status: value.status, scope: value.legalEntityId, lines: value.lines.map(line => ({ id: line.id, sku: line.skuId, uom: line.uom, quantity: line.quantity })) }; }
      const value = await getReceipt(id); return { code: `${value.grnId} · ${value.qcId}`, status: value.status, scope: value.legalEntityId, warehouse: value.warehouseId, lines: value.lines.map(line => ({ id: line.id, sku: line.skuId, uom: line.uom, quantity: line.countedQty, accepted: line.acceptedQty, rejected: line.rejectedQty })) };
    }
    void load().then(value => { if (active) { setDetail(value); setError(""); } }).catch(failure => { if (active) setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : "Không kết nối được API."); });
    return () => { active = false; };
  }, [kind, id, attempt]);
  return <section className="px-5 py-7 sm:px-8 lg:px-11"><div className="flex flex-wrap items-center justify-between gap-3"><h1 className="text-2xl font-bold">Chi tiết {kind === "orders" ? "đơn mua hàng" : kind === "requests" ? "yêu cầu mua hàng" : "phiếu nhận"}</h1><Link href={`/procurement/${kind}`} className="rounded-lg border border-line bg-white px-4 py-2 text-sm">Về danh sách và thao tác</Link></div>{error ? <div role="alert" className="mt-5 rounded-lg bg-rose-50 p-4 text-sm text-rose-700">{error}<button className="ml-3 underline" onClick={() => { setError(""); setAttempt(value => value + 1); }}>Thử lại</button></div> : !detail ? <p className="mt-5 text-sm">Đang tải chứng từ…</p> : <section className="mt-5 rounded-xl border border-line bg-white p-5"><h2 className="font-bold">{detail.code}</h2><p className="mt-3 text-sm">{detail.status} · {detail.scope}{detail.warehouse && ` · Kho ${detail.warehouse}`}</p><div className="mt-4 overflow-x-auto"><table className="w-full min-w-[500px] text-left text-sm"><thead><tr>{["SKU", "UOM", kind === "receipts" ? "Đã đếm" : "Số lượng", "QC đạt", "QC lỗi"].map(header => <th key={header} className="p-3">{header}</th>)}</tr></thead><tbody>{detail.lines.map(line => <tr key={line.id} className="border-t border-line"><td className="p-3">{line.sku}</td><td className="p-3">{line.uom}</td><td className="p-3">{line.quantity}</td><td className="p-3">{line.accepted ?? "—"}</td><td className="p-3">{line.rejected ?? "—"}</td></tr>)}</tbody></table></div></section>}</section>;
}
