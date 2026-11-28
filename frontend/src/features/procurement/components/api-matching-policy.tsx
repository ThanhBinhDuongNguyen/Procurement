"use client";

import { useState } from "react";
import { procurementFetch, ProcurementApiError } from "@/lib/procurement-api/client";
import { getCurrentActor } from "@/lib/procurement-api/auth";

type Policy = { id: string; currency: string; policyVersion: number; unitPriceBasisPoints: number; invoiceVarianceMinor: string; approvedBy: string; evidenceReference: string };
const control = "h-10 rounded-lg border border-line bg-white px-3 text-sm disabled:opacity-50";
export function ApiMatchingPolicy({ entity }: { entity: string }) {
  const [rows, setRows] = useState<Policy[]>([]); const [canApprove, setCanApprove] = useState(false); const [currency, setCurrency] = useState("VND"); const [points, setPoints] = useState("0"); const [limit, setLimit] = useState("0"); const [evidence, setEvidence] = useState(""); const [busy, setBusy] = useState(false); const [loaded, setLoaded] = useState(false); const [error, setError] = useState("");
  async function run(action: () => Promise<void>) { setBusy(true); setError(""); try { await action(); } catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : failure instanceof Error ? failure.message : "Không tải được policy dung sai."); } finally { setBusy(false); } }
  async function load() { setCanApprove((await getCurrentActor()).roles.includes("Approver")); setRows(await procurementFetch<Policy[]>(`/policies/matching-tolerance?legalEntityId=${encodeURIComponent(entity.trim())}`)); setLoaded(true); }
  const version = Math.max(0, ...rows.filter(row => row.currency === currency).map(row => row.policyVersion));
  return <section className="mt-5 rounded-xl border border-line bg-white p-5"><h2 className="font-bold">Dung sai đối chiếu nội bộ</h2><p className="mt-2 text-sm text-muted">Chỉ áp dụng khi đủ lượng phân bổ QC đạt. Kiểm đồng thời chênh lệch đơn giá và tổng chênh lệch tuyệt đối của hóa đơn. 100 basis point = 1%. Mặc định là 0; kết quả local không thay quyết định Finance.</p><button disabled={busy} onClick={() => void run(load)} className={`mt-3 ${control}`}>Tải policy dung sai</button>
    {error && <p role="alert" className="mt-3 text-sm text-rose-700">{error}</p>}
    {loaded && rows.length === 0 && <p className="mt-3 text-sm text-muted">Chưa có policy, áp dụng dung sai 0.</p>}
    {rows.map(row => <p key={row.id} className="mt-3 rounded-lg bg-slate-50 p-3 text-sm">{row.currency} · v{row.policyVersion} · Đơn giá {row.unitPriceBasisPoints} bps · Tổng {row.invoiceVarianceMinor} minor · {row.approvedBy} · {row.evidenceReference}</p>)}
    {canApprove && <form className="mt-4" onSubmit={event => { event.preventDefault(); void run(async () => { if (!/^\d+$/.test(points) || Number(points) > 10000 || !/^\d+$/.test(limit) || BigInt(limit) > BigInt("9223372036854775807")) throw new Error("Basis points từ 0 tới 10000; hạn mức minor nguyên không âm trong Int64."); await procurementFetch("/policies/matching-tolerance", { method: "POST", body: JSON.stringify({ legalEntityId: entity.trim(), currency, expectedPolicyVersion: version, unitPriceBasisPoints: Number(points), invoiceVarianceMinor: limit, evidenceReference: evidence }) }); await load(); }); }}><div className="grid gap-3 md:grid-cols-3">{([["Tiền tệ", currency, setCurrency], ["Dung sai đơn giá (basis points)", points, setPoints], ["Tổng chênh lệch tối đa (minor)", limit, setLimit]] as const).map(([label, value, setter]) => <label key={label} className="text-sm">{label}<input required value={value} onChange={event => setter(event.target.value)} className={`mt-1 w-full ${control}`} /></label>)}</div><label className="mt-3 block text-sm">Bằng chứng phê duyệt policy<input required value={evidence} onChange={event => setEvidence(event.target.value)} className={`mt-1 w-full ${control}`} /></label><button disabled={busy || !evidence.trim()} className={`mt-3 ${control}`}>Phê duyệt phiên bản {version + 1}</button></form>}
  </section>;
}
