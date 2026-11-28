"use client";

import { useState } from "react";
import { acceptPriceException, type RequestDetailApi } from "@/lib/procurement-api/requests";
import type { CurrentActor } from "@/lib/procurement-api/auth";
import { ProcurementApiError } from "@/lib/procurement-api/client";

export function ApiPriceException({ request, actor, onUpdated }: { request: RequestDetailApi; actor: CurrentActor | null; onUpdated: () => Promise<void> }) {
  const [evidence, setEvidence] = useState(""); const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  const unknown = request.lines.some(line => line.unitPriceMinor === "0");
  async function accept() {
    setBusy(true); setError("");
    try { await acceptPriceException(request.id, request.version, evidence); await onUpdated(); }
    catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : "Không lưu được quyết định ngoại lệ giá."); }
    finally { setBusy(false); }
  }
  if (!unknown && request.priceExceptions.length === 0) return null;
  return <section className="mt-5 rounded-lg border border-amber-200 bg-amber-50 p-4 text-sm"><h3 className="font-bold">Ngoại lệ giá chưa xác định</h3>
    {unknown && <><p className="mt-2">Lý do: {request.unknownPriceReason || "Chưa khai báo"}</p><p className="mt-2 text-amber-900">Chấp nhận lý do cho phép tiếp tục làm rõ giá, chưa duyệt ngân sách hoặc cho phép phát hành PO. Người lập phải cập nhật giá xác nhận rồi gửi duyệt phiên bản mới.</p></>}
    {unknown && request.status === "Submitted" && actor?.roles.includes("Approver") && actor.userId !== request.createdBy && <form className="mt-3" onSubmit={event => { event.preventDefault(); void accept(); }}><label className="block">Bằng chứng xem xét ngoại lệ<input required disabled={busy} value={evidence} onChange={event => setEvidence(event.target.value)} className="mt-1 h-10 w-full rounded-lg border border-line bg-white px-3" /></label><button disabled={busy || !evidence.trim()} className="mt-3 rounded-lg border border-amber-300 bg-white px-4 py-2 disabled:opacity-50">Chấp nhận lý do, yêu cầu xác nhận giá</button></form>}
    {error && <p role="alert" className="mt-3 text-rose-700">{error}</p>}
    {request.priceExceptions.map(item => <div key={item.id} className="mt-3 border-t border-amber-200 pt-3"><p>{item.acceptedBy} · {new Date(item.recordedAtUtc).toLocaleString("vi-VN")}</p><p className="mt-1 break-all">{item.reason} · {item.evidenceReference}</p></div>)}
  </section>;
}
