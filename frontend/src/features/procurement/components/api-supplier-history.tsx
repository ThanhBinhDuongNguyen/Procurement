"use client";

import { useState } from "react";
import { procurementFetch, ProcurementApiError } from "@/lib/procurement-api/client";

type Snapshot = { id: string; supplierVersion: number; action: string; actor: string; reason: string; snapshotJson: string; recordedAtUtc: string };
const labels: Record<string, string> = { Created: "Tạo hồ sơ", Verified: "Xác minh", Blocked: "Khóa hồ sơ", PaymentAccountApproved: "Duyệt tài khoản nhận tiền" };
export function ApiSupplierHistory({ supplierId }: { supplierId: string }) {
  const [rows, setRows] = useState<Snapshot[] | null>(null); const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  async function load() { setBusy(true); setError(""); try { setRows(await procurementFetch<Snapshot[]>(`/suppliers/${supplierId}/history`)); } catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : "Không tải được lịch sử NCC."); } finally { setBusy(false); } }
  return <section className="mt-5 border-t border-line pt-4"><h3 className="font-bold">Lịch sử hồ sơ NCC</h3><button disabled={busy} onClick={() => void load()} className="mt-3 rounded-lg border border-line px-4 py-2 text-sm disabled:opacity-50">Tải lịch sử theo phiên bản</button>
    {error && <p role="alert" className="mt-3 text-sm text-rose-700">{error}</p>}{rows?.length === 0 && <p className="mt-3 text-sm text-muted">Chưa có bản chụp lịch sử. Hệ thống không dựng lại những thay đổi trước khi tính năng này được áp dụng.</p>}
    {rows?.map(row => { const data = JSON.parse(row.snapshotJson) as { Name: string; CountryCode: string; TaxIdentity: string; status: string; PaymentAccountReference: string | null }; return <article key={row.id} className="mt-3 rounded-lg bg-slate-50 p-3 text-sm"><h4 className="font-semibold">v{row.supplierVersion} · {labels[row.action] ?? row.action}</h4><p className="mt-2">{data.Name} · {data.CountryCode} · MST {data.TaxIdentity} · {data.status}</p><p className="mt-1">Tài khoản tham chiếu: {data.PaymentAccountReference ?? "Chưa có"}</p><p className="mt-2 break-all">{row.reason}</p><p className="mt-1 text-xs text-muted">{row.actor} · {new Date(row.recordedAtUtc).toLocaleString("vi-VN")}</p></article>; })}
  </section>;
}
