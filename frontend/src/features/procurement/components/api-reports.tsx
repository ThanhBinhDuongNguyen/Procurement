"use client";

import { useProcurementScope } from "../hooks/use-procurement-scope";

import { useState } from "react";
import { getReportSummary, type ReportSummary } from "@/lib/procurement-api/reports";
import { ProcurementApiError } from "@/lib/procurement-api/client";

export function ApiReports() {
  const { entity, setEntity, activateScope } = useProcurementScope(() => load());
  const [currency, setCurrency] = useState("VND");
  const [data, setData] = useState<ReportSummary | null>(null);
  const [error, setError] = useState("");
  const [loading, setLoading] = useState(false);
  async function load() {
    setLoading(true); setError(""); setData(null);
    try { setData(await getReportSummary(entity.trim(), currency)); }
    catch (failure) {
      setError(failure instanceof ProcurementApiError
        ? failure.status === 401 ? "Phiên đăng nhập chưa có hoặc đã hết hạn." : `${failure.code}: ${failure.message}`
        : "Không kết nối được Procurement API. Kiểm tra backend và thử lại.");
    } finally { setLoading(false); }
  }
  return <section className="px-5 py-7 sm:px-8 lg:px-11">
    <h1 className="text-2xl font-bold">Báo cáo Procurement</h1>
    <p className="mt-2 text-sm text-muted">Dữ liệu từ API · ngân sách và nghĩa vụ mua hàng cục bộ.</p>
    <form onSubmit={(event) => { event.preventDefault(); if (activateScope()) return; void load(); }} className="mt-6 flex flex-wrap items-end gap-3">
      <label className="text-sm font-semibold">Pháp nhân<input required value={entity} disabled={loading} onChange={(event) => { setEntity(event.target.value); setData(null); }} className="mt-1 block h-10 rounded-lg border border-line bg-white px-3" /></label>
      <label className="text-sm font-semibold">Tiền tệ<select value={currency} disabled={loading} onChange={(event) => { setCurrency(event.target.value); setData(null); }} className="mt-1 block h-10 rounded-lg border border-line bg-white px-3"><option>VND</option><option>USD</option></select></label>
      <button disabled={loading} className="h-10 rounded-lg bg-brand-700 px-4 text-sm font-semibold text-white disabled:opacity-50">{loading ? "Đang tải…" : "Xem báo cáo"}</button>
    </form>
    {error && <p role="alert" className="mt-5 rounded-lg bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}
    {data && <><div className="mt-6 grid gap-4 sm:grid-cols-3">{[["PO đang mở", data.openOrders], ["Hồ sơ ngoại lệ đang mở", data.openExceptions], ["Nghĩa vụ còn lại", `${data.openObligationMinor} ${data.currency}`]].map(([label, value]) => <div key={label} className="rounded-xl border border-line bg-white p-5"><p className="text-sm text-muted">{label}</p><p className="mt-2 text-xl font-bold">{value}</p></div>)}</div><p className="mt-5 text-xs text-muted">Snapshot: {data.snapshotAt} · {data.timezone} · Định nghĩa: {data.definitionVersion} · Nguồn: {data.source}</p></>}
    {!data && !error && !loading && <p className="mt-6 text-sm text-muted">Chọn phạm vi rồi xem báo cáo.</p>}
  </section>;
}
