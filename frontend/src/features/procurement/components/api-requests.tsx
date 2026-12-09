"use client";

import { useProcurementScope } from "../hooks/use-procurement-scope";

import { ApiPriceException } from "./api-price-exception";
import { useRef, useState } from "react";
import { DocumentDialog } from "./document-dialog";
import { getCurrentActor, type CurrentActor } from "@/lib/procurement-api/auth";
import { cancelRequest, createRequest, decideRequest, getRequest, listRequests, submitRequest, updateRequest, type RequestApiDto, type RequestDetailApi } from "@/lib/procurement-api/requests";
import { ProcurementApiError } from "@/lib/procurement-api/client";
import { isPositiveDecimal } from "@/utils/decimal";

const labels: Record<string, string> = { Draft: "Nháp", Submitted: "Chờ duyệt", Approved: "Đã duyệt", Rejected: "Trả về", Cancelled: "Đã hủy", PriceClarification: "Cần xác nhận giá" };
const control = "h-10 rounded-lg border border-line bg-white px-3 text-sm";
type DraftLine = { key: number; skuId: string; uom: string; quantity: string; price: string };

export function ApiRequests() {
  const { entity: scope, setEntity: setScope, activateScope } = useProcurementScope(() => run(async () => { setSelected(null); await refresh(); }));
  const [actor, setActor] = useState<CurrentActor | null>(null);
  const [rows, setRows] = useState<RequestApiDto[] | null>(null);
  const [selected, setSelected] = useState<RequestDetailApi | null>(null);
  const requestTrigger = useRef<HTMLButtonElement | null>(null);
  const detailOpen = selected !== null;
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [creating, setCreating] = useState(false);
  const [editing, setEditing] = useState<RequestDetailApi | null>(null);
  const [editReason, setEditReason] = useState("");
  const [code, setCode] = useState("");
  const [costCenter, setCostCenter] = useState("");
  const [unknownPriceReason, setUnknownPriceReason] = useState("");
  const [demandReference, setDemandReference] = useState(""); const [splitReason, setSplitReason] = useState("");
  const [needBy, setNeedBy] = useState("");
  const [reason, setReason] = useState("");
  const [lines, setLines] = useState<DraftLine[]>([{ key: 1, skuId: "", uom: "EA", quantity: "1", price: "0" }]);
  const permitted = (...roles: string[]) => actor?.roles.some(role => roles.includes(role)) ?? false;
  async function run(operation: () => Promise<void>) {
    setBusy(true); setError(""); setNotice("");
    try { await operation(); }
    catch (failure) {
      setError(failure instanceof ProcurementApiError
        ? failure.status === 401 ? "Cần đăng nhập API qua thanh header."
          : failure.status === 403 ? "Tài khoản không có quyền hoặc không thuộc phạm vi đã chọn."
            : failure.status === 409 ? `Dữ liệu đã thay đổi hoặc thao tác xung đột (${failure.code}). Tải lại trước khi tiếp tục.`
              : `${failure.code}: ${failure.message}`
        : failure instanceof Error ? failure.message : "Không kết nối được API.");
    } finally { setBusy(false); }
  }
  function closeDetail() {
    setSelected(null); setCreating(false); setEditing(null); setReason(""); setError(""); setNotice("");
  }
  async function refresh() {
    const current = await getCurrentActor(); setActor(current);
    const result = await listRequests(scope.trim()); setRows(result);
  }
  async function act(action: "submit" | "approve" | "reject" | "cancel") {
    if (!selected) return;
    await run(async () => {
      if (action === "submit") await submitRequest(selected.id, selected.version);
      else if (action === "cancel") await cancelRequest(selected.id, selected.version, reason);
      else await decideRequest(selected.id, action, selected.version, reason);
      setSelected(await getRequest(selected.id)); await refresh(); setReason(""); setNotice("Đã lưu thay đổi vào hệ thống.");
    });
  }
  async function create() {
    await run(async () => {
      const parsed = lines.map(line => ({ skuId: line.skuId.trim(), uom: line.uom.trim(), quantity: line.quantity.trim(), unitPriceMinor: line.price.trim() }));
      if (parsed.some(line => !line.skuId || !line.uom || !isPositiveDecimal(line.quantity) || !/^\d+$/.test(line.unitPriceMinor) || BigInt(line.unitPriceMinor) > BigInt("9223372036854775807"))) throw new Error("SKU/UOM, số lượng hoặc giá tiền không hợp lệ.");
      const body = { costCenter, currency: editing?.currency ?? "VND", needByUtc: new Date(`${needBy}T00:00:00+07:00`).toISOString(), demandReference: editing ? editing.demandReference ?? "" : demandReference, splitReason: editing ? editing.splitReason ?? "" : splitReason, unknownPriceReason, lines: parsed };
      const result = editing ? await updateRequest(editing.id, { ...body, expectedVersion: editing.version, reason: editReason }) : await createRequest({ ...body, legalEntityId: scope.trim(), code });
      await refresh(); setSelected(await getRequest(result.id)); setCreating(false); setEditing(null); setNotice("Đã lưu yêu cầu mua trên server.");
    });
  }
  const messages = <>
    {error && <p role="alert" className="mt-4 rounded-lg bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}
    {notice && <p role="status" className="mt-4 rounded-lg bg-emerald-50 p-4 text-sm text-emerald-700">{notice}</p>}
  </>;
  const requestForm = creating && (<form onSubmit={event => { event.preventDefault(); void create(); }} className="mt-5 rounded-xl border border-line bg-white p-5">
      <h2 className="font-bold">{editing ? `Sửa ${editing.code} · v${editing.version}` : "Tạo yêu cầu mua"}</h2><div className="mt-4 grid gap-3 md:grid-cols-3">
        <label className="text-sm">Mã PR<input required disabled={!!editing} value={code} onChange={event => setCode(event.target.value)} className={`mt-1 w-full ${control}`} /></label>
        <label className="text-sm">Trung tâm chi phí<input required value={costCenter} onChange={event => setCostCenter(event.target.value)} className={`mt-1 w-full ${control}`} /></label>
        <label className="text-sm">Ngày cần hàng<input required type="date" value={needBy} onChange={event => setNeedBy(event.target.value)} className={`mt-1 w-full ${control}`} /></label>
      </div>
      <div className="mt-4 grid gap-3 md:grid-cols-2"><label className="text-sm">Tham chiếu nhu cầu mua<input value={editing ? editing.demandReference ?? "" : demandReference} onChange={event => editing ? setEditing({ ...editing, demandReference: event.target.value }) : setDemandReference(event.target.value)} className={`mt-1 w-full ${control}`} /></label><label className="text-sm">Lý do tách nhu cầu thành nhiều PR<input value={editing ? editing.splitReason ?? "" : splitReason} onChange={event => editing ? setEditing({ ...editing, splitReason: event.target.value }) : setSplitReason(event.target.value)} className={`mt-1 w-full ${control}`} /></label></div>
      <label className="mt-4 block text-sm">Lý do chưa xác định giá (bắt buộc nếu có dòng giá 0)<input value={unknownPriceReason} onChange={event => setUnknownPriceReason(event.target.value)} className={`mt-1 w-full ${control}`} /></label>
      {lines.map((line, index) => <div key={line.key} className="mt-4 grid gap-2 sm:grid-cols-4">{([['skuId', 'SKU'], ['uom', 'Đơn vị'], ['quantity', 'Số lượng'], ['price', 'Đơn giá VND']] as const).map(([field, label]) => <label key={field} className="text-sm">{label} · {index + 1}<input required value={line[field]} onChange={event => setLines(current => current.map(item => item.key === line.key ? { ...item, [field]: event.target.value } : item))} className={`mt-1 w-full ${control}`} /></label>)}</div>)}
      {editing && <label className="mt-4 block text-sm">Lý do chỉnh sửa<input required value={editReason} onChange={event => setEditReason(event.target.value)} className={`mt-1 w-full ${control}`} /></label>}
      <div className="mt-4 flex gap-3"><button type="button" disabled={busy} onClick={() => setLines(current => [...current, { key: Math.max(...current.map(x => x.key)) + 1, skuId: "", uom: "EA", quantity: "1", price: "0" }])} className={control}>Thêm dòng</button><button disabled={busy} className="rounded-lg bg-brand-700 px-4 text-sm font-semibold text-white disabled:opacity-50">{editing ? "Lưu chỉnh sửa" : "Lưu nháp"}</button><button type="button" disabled={busy} onClick={() => { setCreating(false); setEditing(null); }} className={control}>Đóng biểu mẫu</button></div>
    </form>);
  return <section className="px-5 py-7 sm:px-8 lg:px-11">
    <h1 className="text-2xl font-bold">Yêu cầu mua hàng</h1><p className="mt-2 text-sm text-muted">Chế độ API · các thay đổi được lưu trên server.</p>
    <form onSubmit={event => { event.preventDefault(); if (activateScope()) return; void run(async () => { setSelected(null); await refresh(); }); }} className="mt-5 flex flex-wrap items-end gap-3">
      <label className="text-sm font-semibold">Pháp nhân<input required className={`mt-1 block ${control}`} value={scope} disabled={busy} onChange={event => { setScope(event.target.value); setRows(null); setSelected(null); setCreating(false); }} /></label>
      <button disabled={busy} className={`${control} font-semibold disabled:opacity-50`}>{busy ? "Đang xử lý…" : "Tải danh sách"}</button>
      {permitted("Requester", "Buyer") && <button type="button" disabled={busy} onClick={event => { requestTrigger.current = event.currentTarget; setCreating(true); setEditing(null); setSelected(null); setCode(""); setUnknownPriceReason(""); setCostCenter(""); setNeedBy(""); setLines([{ key: 1, skuId: "", uom: "EA", quantity: "1", price: "0" }]); }} className="h-10 rounded-lg bg-brand-700 px-4 text-sm font-semibold text-white">Tạo PR</button>}
    </form>
    {!selected && messages}
    {creating && !selected && requestForm}
    {rows && <div className="mt-5 overflow-x-auto rounded-xl border border-line bg-white"><table className="w-full min-w-[660px] text-left text-sm"><thead><tr className="border-b border-line bg-slate-50">{["Mã PR", "Trạng thái", "Cost center", "Số dòng", "Version"].map(header => <th key={header} className="p-3">{header}</th>)}</tr></thead><tbody>{rows.map(row => <tr key={row.id} className="border-b border-line"><td className="p-3"><button disabled={busy} onClick={event => { requestTrigger.current = event.currentTarget; void run(async () => { setSelected(await getRequest(row.id)); setCreating(false); setEditing(null); setReason(""); }); }} className="font-semibold text-brand-700 underline">{row.code}</button></td><td className="p-3">{labels[row.status] ?? row.status}</td><td className="p-3">{row.costCenter}</td><td className="p-3">{row.lineCount}</td><td className="p-3">{row.version}</td></tr>)}</tbody></table>{rows.length === 0 && <p className="p-5 text-sm text-muted">Chưa có PR trong phạm vi này.</p>}</div>}
    <DocumentDialog open={detailOpen} title={selected ? `${editing ? "Sửa " : ""}${selected.code}` : ""}
      subtitle={selected ? `${labels[selected.status] ?? selected.status} · v${selected.version}` : ""}
      busy={busy} returnFocusRef={requestTrigger} onClose={closeDetail}>
      {selected && <>
          {messages}
          {creating && editing ? requestForm : <section className="pt-5"><p className="text-sm text-muted">Người lập: {selected.createdBy} · {selected.currency}</p>
      <div className="mt-3 space-y-2">{selected.lines.map(line => <p key={line.id} className="rounded-lg bg-slate-50 p-3 text-sm">{line.skuId} · {line.quantity} {line.uom} · Đơn giá {line.unitPriceMinor} {selected.currency}<span className="mt-1 block select-all break-all text-xs text-muted">ID dòng PR (mapping import): {line.id}</span></p>)}</div>
      <label className="mt-4 block text-sm">Lý do / ghi chú<input value={reason} onChange={event => setReason(event.target.value)} className={`mt-1 w-full ${control}`} /></label>
      <p className="mt-3 text-sm">Nhu cầu: {selected.demandReference || "PR riêng"} · {selected.splitReason || "Không khai báo tách"}</p>{selected.revisions.slice(-1).map(revision => <p key={revision.id} className="mt-2 rounded-lg bg-amber-50 p-3 text-sm text-amber-800">Snapshot duyệt: policy v{revision.approvalPolicyVersion} · Role {revision.requiredApprovalRole || "Approver (legacy)"} · Tổng nhu cầu {revision.demandAmountMinor} {selected.currency} minor</p>)}
      <div className="mt-3 flex flex-wrap gap-2">
        {selected.createdBy === actor?.userId && permitted("Requester", "Buyer") && ["Draft", "Rejected", "PriceClarification"].includes(selected.status) && <button disabled={busy} onClick={() => { setEditing(selected); setUnknownPriceReason(selected.unknownPriceReason ?? ""); setCreating(true); setCode(selected.code); setCostCenter(selected.costCenter); setNeedBy(new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Ho_Chi_Minh", year: "numeric", month: "2-digit", day: "2-digit" }).format(new Date(selected.needByUtc))); setEditReason(""); setLines(selected.lines.map((line, index) => ({ key: index + 1, skuId: line.skuId, uom: line.uom, quantity: line.quantity, price: line.unitPriceMinor }))); }} className={control}>Sửa PR</button>}
        {selected.createdBy === actor?.userId && permitted("Requester", "Buyer") && ["Draft", "Rejected", "PriceClarification"].includes(selected.status) && <button disabled={busy} onClick={() => void act("submit")} className={control}>Gửi duyệt</button>}
        {permitted("Approver") && selected.createdBy !== actor?.userId && selected.status === "Submitted" && <><button disabled={busy || selected.lines.some(line => line.unitPriceMinor === "0")} onClick={() => void act("approve")} className={control}>Duyệt</button><button disabled={busy || !reason.trim()} onClick={() => void act("reject")} className={control}>Trả về</button></>}
        {permitted("Requester", "Buyer") && selected.status !== "Cancelled" && (selected.createdBy === actor?.userId || permitted("Buyer")) && <button disabled={busy || !reason.trim()} onClick={() => void act("cancel")} className={control}>Hủy PR</button>}
      </div><ApiPriceException key={`${selected.id}:${selected.version}`} request={selected} actor={actor} onUpdated={async () => { const updated = await getRequest(selected.id); setSelected(current => current?.id === updated.id ? updated : current); await refresh(); }} /><h3 className="mt-5 text-sm font-bold">Lịch sử trình duyệt</h3>{selected.revisions.map(revision => <p key={revision.id} className="mt-2 text-xs text-muted">v{revision.requestVersion} · {revision.submittedBy} · {revision.recordedAtUtc}</p>)}
          </section>}
      </>}
    </DocumentDialog>
  </section>;
}
