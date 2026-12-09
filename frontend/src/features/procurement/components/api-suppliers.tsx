"use client";

import { useProcurementScope } from "../hooks/use-procurement-scope";
import { ApiSupplierHistory } from "./api-supplier-history";

import { useRef, useState } from "react";
import { DocumentDialog } from "./document-dialog";
import { getCurrentActor, type CurrentActor } from "@/lib/procurement-api/auth";
import { ProcurementApiError } from "@/lib/procurement-api/client";
import { approveAccount, blockSupplier, createSupplier, getAccountProposals, listSuppliers, proposeAccount, verifySupplier, type AccountProposal, type SupplierApiDto } from "@/lib/procurement-api/suppliers";

const control = "h-10 rounded-lg border border-line bg-white px-3 text-sm disabled:opacity-50";
const labels = { Draft: "Nháp", Verified: "Đã xác minh", Blocked: "Đã khóa" };
export function ApiSuppliers() {
  const { entity, setEntity, activateScope } = useProcurementScope(() => run(async () => { setSelected(null); setProposals([]); await reload(); })); const [actor, setActor] = useState<CurrentActor | null>(null);
  const [rows, setRows] = useState<SupplierApiDto[] | null>(null); const [selected, setSelected] = useState<SupplierApiDto | null>(null);
  const [proposals, setProposals] = useState<AccountProposal[]>([]);
  const [busy, setBusy] = useState(false); const [error, setError] = useState(""); const [notice, setNotice] = useState("");
  const [code, setCode] = useState(""); const [name, setName] = useState(""); const [country, setCountry] = useState("VN"); const [tax, setTax] = useState("");
  const [reason, setReason] = useState(""); const [account, setAccount] = useState(""); const [evidence, setEvidence] = useState(""); const [verification, setVerification] = useState("");
  const detailTrigger = useRef<HTMLButtonElement | null>(null);
  function closeDetail() {
    setSelected(null); setProposals([]); setError(""); setNotice("");
    setReason(""); setAccount(""); setEvidence(""); setVerification("");
  }
  const allowed = (...roles: string[]) => actor?.roles.some(role => roles.includes(role)) ?? false;
  async function run(action: () => Promise<void>) {
    setBusy(true); setError(""); setNotice("");
    try { await action(); } catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : "Không kết nối được API."); }
    finally { setBusy(false); }
  }
  async function reload(id?: string, openDetail = false) {
    setActor(await getCurrentActor()); const result = await listSuppliers(entity.trim()); setRows(result);
    if (id) { const changes = await getAccountProposals(id); setSelected(current => openDetail || current?.id === id ? result.find(x => x.id === id) ?? null : current); setProposals(changes); }
  }
  const messages = <>{error && <p role="alert" className="mt-4 rounded-lg bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}{notice && <p role="status" className="mt-4 rounded-lg bg-emerald-50 p-4 text-sm text-emerald-700">{notice}</p>}</>;
  return <section className="px-5 py-7 sm:px-8 lg:px-11"><h1 className="text-2xl font-bold">Nhà cung cấp</h1><p className="mt-2 text-sm text-muted">Hồ sơ và thay đổi tài khoản được lưu trên server.</p>
    <form className="mt-5 flex flex-wrap items-end gap-3" onSubmit={event => { event.preventDefault(); if (activateScope()) return; void run(async () => { setSelected(null); setProposals([]); await reload(); }); }}><label className="text-sm">Pháp nhân<input required disabled={busy} value={entity} onChange={event => { setEntity(event.target.value); setRows(null); setSelected(null); setActor(null); }} className={`mt-1 block ${control}`} /></label><button disabled={busy} className={control}>{busy ? "Đang xử lý…" : "Tải danh sách"}</button></form>
    {!selected && messages}
    {allowed("Buyer", "Admin") && <form className="mt-5 rounded-xl border border-line bg-white p-5" onSubmit={event => { event.preventDefault(); void run(async () => { await createSupplier({ legalEntityId: entity.trim(), code, name, countryCode: country, taxIdentity: tax }); await reload(); setCode(""); setName(""); setTax(""); setNotice("Đã tạo hồ sơ nháp."); }); }}><h2 className="font-bold">Tạo hồ sơ nhà cung cấp</h2><div className="mt-3 grid gap-3 md:grid-cols-4">{[["Mã NCC", code, setCode], ["Tên", name, setName], ["Quốc gia", country, setCountry], ["Mã số thuế", tax, setTax]].map(([label, value, setter]) => <label key={label as string} className="text-sm">{label as string}<input required disabled={busy} value={value as string} onChange={event => (setter as (value: string) => void)(event.target.value)} className={`mt-1 w-full ${control}`} /></label>)}</div><button disabled={busy} className={`mt-4 ${control}`}>Lưu nháp</button></form>}
    {rows && <div className="mt-5 overflow-x-auto rounded-xl border border-line bg-white"><table className="w-full min-w-[600px] text-left text-sm"><thead><tr>{["Mã", "Tên", "Trạng thái", "Version", ""].map((header, index) => <th key={index} className="p-3">{header}</th>)}</tr></thead><tbody>{rows.map(row => <tr key={row.id} className="border-t border-line"><td className="p-3">{row.code}</td><td className="p-3">{row.name}</td><td className="p-3">{labels[row.status]}</td><td className="p-3">{row.version}</td><td className="p-3"><button disabled={busy || !allowed("Buyer", "Admin", "Approver")} className={control} onClick={event => { detailTrigger.current = event.currentTarget; void run(async () => { setSelected(row); setProposals([]); setReason(""); setAccount(""); setEvidence(""); setVerification(""); setProposals(await getAccountProposals(row.id)); }); }}>Chi tiết</button></td></tr>)}</tbody></table>{rows.length === 0 && <p className="p-4 text-sm text-muted">Chưa có hồ sơ trong phạm vi này.</p>}</div>}
    <DocumentDialog open={selected !== null} title={selected ? `${selected.code} · ${selected.name}` : ""} subtitle={selected ? `${labels[selected.status]} · v${selected.version}` : ""} busy={busy} returnFocusRef={detailTrigger} onClose={closeDetail}>
      {selected && <section className="pt-5">{messages}<div className="mt-4 flex flex-wrap gap-3">
      {allowed("Buyer", "Admin") && selected.status === "Draft" && <button disabled={busy} className={control} onClick={() => void run(async () => { await verifySupplier(selected.id, selected.version); await reload(selected.id); setNotice("Đã xác minh hồ sơ."); })}>Xác minh</button>}
      {allowed("Buyer", "Admin") && selected.status !== "Blocked" && <><input aria-label="Lý do khóa" placeholder="Lý do khóa" value={reason} onChange={event => setReason(event.target.value)} className={control} /><button disabled={busy || !reason.trim()} className={control} onClick={() => void run(async () => { await blockSupplier(selected.id, selected.version, reason); await reload(selected.id); setNotice("Đã khóa NCC; PO đang mở được đưa vào hàng chờ xử lý."); })}>Khóa NCC</button></>}
    </div>
    {allowed("Buyer", "Admin") && selected.status === "Verified" && <form className="mt-5 space-y-3 border-t border-line pt-4" onSubmit={event => { event.preventDefault(); void run(async () => { await proposeAccount(selected.id, selected.version, account, evidence); await reload(selected.id); setAccount(""); setNotice("Đã gửi proposal. Cần người khác xác minh và duyệt."); }); }}><h3 className="text-sm font-bold">Đề xuất đổi tài khoản nhận tiền</h3><label className="block text-sm">Tham chiếu tài khoản<input required disabled={busy} value={account} onChange={event => setAccount(event.target.value)} className={`mt-1 block w-full ${control}`} /></label><label className="block text-sm">Evidence tham chiếu<input required disabled={busy} value={evidence} onChange={event => setEvidence(event.target.value)} className={`mt-1 block w-full ${control}`} /></label><button disabled={busy} className={control}>Gửi đề xuất</button></form>}
    <h3 className="mt-5 text-sm font-bold">Lịch sử đề xuất tài khoản</h3><label className="mt-3 block text-sm">Evidence xác minh độc lập<input value={verification} onChange={event => setVerification(event.target.value)} className={`mt-1 block w-full ${control}`} /></label>
    {proposals.map(proposal => <div key={proposal.id} className="mt-3 rounded-lg bg-slate-50 p-3 text-sm"><p>{proposal.id} · Người đề xuất: {proposal.proposedBy} · Supplier v{proposal.supplierVersion}</p><p className="mt-1">Evidence: {proposal.evidenceReference}</p><p className="mt-1">{proposal.approvedBy ? `Đã duyệt bởi ${proposal.approvedBy}` : "Chờ duyệt"}</p>{!proposal.approvedBy && allowed("Approver", "Admin") && <button disabled={busy || !verification.trim() || proposal.proposedBy === actor?.userId || proposal.supplierVersion !== selected.version} className={`mt-2 ${control}`} onClick={() => void run(async () => { await approveAccount(proposal.id, proposal.version, verification); await reload(selected.id); setNotice("Đã duyệt thay đổi tài khoản."); })}>Duyệt đổi tài khoản</button>}</div>)}
    <ApiSupplierHistory key={`${selected.id}:${selected.version}`} supplierId={selected.id} />
      </section>}
    </DocumentDialog>
  </section>;
}
