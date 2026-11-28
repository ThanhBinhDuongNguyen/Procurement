"use client";

import { useState } from "react";
import { procurementFetch, ProcurementApiError } from "@/lib/procurement-api/client";

type Drain = { legalEntityId: string; warehouseId: string; checkedAtUtc: string; ready: boolean; messages: { id: string; businessKey: string; deliveryStatus: string; version: number; reason: string | null }[] };
const reasons: Record<string, string> = { OUTBOX_SCOPE_UNVERIFIED: "Chưa xác định được kho của thông điệp", OUTBOX_LEASE_ACTIVE: "Worker đang giữ lease gửi", OUTBOX_NOT_DRAINED: "Chưa có kết quả giao nhận được xác nhận" };

export function ApiSourceDrain({ sourceId }: { sourceId: string }) {
  const [result, setResult] = useState<Drain | null>(null); const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  async function load() {
    setBusy(true); setError(""); setResult(null);
    try { setResult(await procurementFetch<Drain>(`/sources/${sourceId}/drain-status`)); }
    catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : "Không tải được tình trạng outbox."); }
    finally { setBusy(false); }
  }
  return <section className="mt-3 rounded-lg border border-line bg-white p-3 text-sm"><button disabled={busy} onClick={() => void load()} className="rounded-lg border border-line px-3 py-2 disabled:opacity-50">{busy ? "Đang kiểm tra…" : "Kiểm tra outbox trước cutover"}</button>
    {error && <p role="alert" className="mt-2 text-rose-700">{error}</p>}
    {result && <><p className={`mt-3 font-semibold ${result.ready ? "text-emerald-700" : "text-amber-700"}`}>{result.ready ? "Outbox đã drain tại thời điểm kiểm tra" : "Còn thông điệp chặn chuyển nguồn"}</p><p className="mt-1 text-muted">Kho {result.warehouseId} · {new Date(result.checkedAtUtc).toLocaleString("vi-VN")}. Server kiểm tra lại ở từng bước. ACK chỉ xác nhận giao nhận, chưa chứng minh WMS đã áp dụng.</p>
      {result.messages.map(row => <div key={row.id} className="mt-2 break-all border-t border-line pt-2"><p>{row.businessKey} · {row.deliveryStatus} · v{row.version}</p>{row.reason && <p className="mt-1 text-amber-700">{reasons[row.reason] ?? row.reason}</p>}</div>)}
    </>}
  </section>;
}
