"use client";

import { useProcurementScope } from "../hooks/use-procurement-scope";

import { useRef, useState } from "react";
import { getCurrentActor } from "@/lib/procurement-api/auth";
import { ProcurementApiError } from "@/lib/procurement-api/client";
import { commitReceiptImport, downloadImportErrors, getImportRows, getImportBatch, revalidateImport, previewReceiptCsv, previewMasterCsv, type ImportEvidenceRow, type ImportPreview } from "@/lib/procurement-api/imports";

const labels: Record<string, string> = { Accepted: "Hợp lệ", Applied: "Đã ghi nhận", Duplicate: "Trùng", Rejected: "Không hợp lệ", Pending: "Chờ bổ sung" };
export function ApiImports() {
  const { entity: scope, setEntity: setScope } = useProcurementScope();
  const [kind, setKind] = useState<"receipt" | "sku" | "po">("receipt"); const [step, setStep] = useState("1"); const [terms, setTerms] = useState(""); const [mapping, setMapping] = useState("{}");
  const [file, setFile] = useState<File | null>(null);
  const [preview, setPreview] = useState<ImportPreview | null>(null);
  const [rows, setRows] = useState<ImportEvidenceRow[]>([]);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [busy, setBusy] = useState(false);
  const [canCommit, setCanCommit] = useState(false);
  const [savedId, setSavedId] = useState(""); const [correction, setCorrection] = useState<{ id: string; version: number } | null>(null); const [correctionReason, setCorrectionReason] = useState(""); const [recheckEvidence, setRecheckEvidence] = useState("");
  const previewKey = useRef(""); const commitKey = useRef("");
  function reset() { setPreview(null); setRows([]); setError(""); setNotice(""); previewKey.current = ""; commitKey.current = ""; }
  async function run(action: () => Promise<void>) {
    setBusy(true); setError(""); setNotice("");
    try { await action(); }
    catch (failure) { setError(failure instanceof ProcurementApiError ? `${failure.status} · ${failure.code}: ${failure.message}` : failure instanceof Error ? failure.message : "Không kết nối được API."); }
    finally { setBusy(false); }
  }
  async function inspect() {
    await run(async () => {
      if (!file) throw new Error("Chọn file CSV trước khi preview.");
      if (file.size > 2_000_000) throw new Error("File vượt giới hạn 2 MB.");
      const actor = await getCurrentActor(); setCanCommit(actor.roles.includes(kind === "receipt" ? "WarehouseQc" : kind === "sku" ? "Admin" : "Buyer"));
      previewKey.current ||= crypto.randomUUID();
      const csv = await file.text();
      if (correction && !correctionReason.trim()) throw new Error("Cần lý do tạo bản sửa file.");
      const reference = correction ? { correctionOfBatchId: correction.id, correctionExpectedVersion: correction.version, correctionReason } : {};
      let approvedRequestLines: Record<string, string> | undefined;
      if (kind === "po") { const parsed: unknown = JSON.parse(mapping); if (!parsed || Array.isArray(parsed) || typeof parsed !== "object" || Object.values(parsed).some(value => typeof value !== "string")) throw new Error("Mapping phải là object poLineId nguồn → ID dòng PR đã duyệt."); approvedRequestLines = parsed as Record<string, string>; }
      const result = kind === "receipt" ? await previewReceiptCsv(scope.trim(), csv, previewKey.current, reference) : await previewMasterCsv(kind, { legalEntityId: scope.trim(), csv, quantityStep: kind === "sku" ? step : undefined, paymentTerms: kind === "po" ? terms : undefined, approvedRequestLines, ...reference }, previewKey.current);
      setPreview(result); setRows(await getImportRows(result.id));
    });
  }
  async function commit() {
    if (!preview) return;
    await run(async () => {
      commitKey.current ||= crypto.randomUUID();
      const result = await commitReceiptImport(preview, commitKey.current);
      setPreview(result); setRows(await getImportRows(result.id)); setNotice("Đã commit các hồ sơ hợp lệ. PO nhập ở trạng thái nháp; receipt/QC và SKU được ghi theo quyền tương ứng.");
    });
  }
  async function download() {
    if (!preview) return;
    await run(async () => {
      const blob = await downloadImportErrors(preview.id); const url = URL.createObjectURL(blob);
      const anchor = document.createElement("a"); anchor.href = url; anchor.download = "procurement-import-errors.csv"; anchor.click(); setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
  }
  async function restore(id: string) {
    const [current, evidence, actor] = await Promise.all([getImportBatch(id.trim()), getImportRows(id.trim()), getCurrentActor()]);
    setPreview(current); setRows(evidence); setScope(current.legalEntityId); setCorrection(null); previewKey.current = ""; commitKey.current = "";
    const kinds = [...new Set(evidence.map(row => row.kind))]; setCanCommit(kinds.every(kind => actor.roles.includes(kind === "Sku" ? "Admin" : kind === "PurchaseOrder" ? "Buyer" : "WarehouseQc")));
    if (kinds.length === 1) setKind(kinds[0] === "Sku" ? "sku" : kinds[0] === "PurchaseOrder" ? "po" : "receipt");
  }
  return <section className="px-5 py-7 sm:px-8 lg:px-11">
    <h1 className="text-2xl font-bold">Nhập dữ liệu Procurement</h1><p className="mt-2 text-sm text-muted">Chọn loại dữ liệu và CSV → kiểm tra hồ sơ → commit phần hợp lệ.</p>
    <form className="mt-4 flex flex-wrap gap-3" onSubmit={event => { event.preventDefault(); void run(() => restore(savedId)); }}><input required disabled={busy} aria-label="ID batch đã lưu" placeholder="ID batch đã lưu" value={savedId} onChange={event => setSavedId(event.target.value)} className="h-10 w-80 rounded-lg border border-line px-3 text-sm" /><button disabled={busy} className="h-10 rounded-lg border border-line bg-white px-3 text-sm">Tải batch đã lưu</button></form>
    {correction && <label className="mt-4 block text-sm">Sửa batch {correction.id} · v{correction.version}<input required value={correctionReason} onChange={event => { setCorrectionReason(event.target.value); reset(); }} placeholder="Lý do sửa file / mapping" className="mt-1 block h-10 w-full rounded-lg border border-line px-3" /><button type="button" disabled={busy} className="mt-2 text-xs underline" onClick={() => { setCorrection(null); reset(); }}>Bỏ liên kết bản sửa</button></label>}
    <form onSubmit={event => { event.preventDefault(); void inspect(); }} className="mt-6 flex flex-wrap items-end gap-3 rounded-xl border border-line bg-white p-5">
      <label className="text-sm font-semibold">Pháp nhân<input required disabled={busy} value={scope} onChange={event => { setScope(event.target.value); setCorrection(null); reset(); }} className="mt-1 block h-10 rounded-lg border border-line px-3" /></label>
      <label className="text-sm font-semibold">Loại dữ liệu<select disabled={busy} value={kind} onChange={event => { setKind(event.target.value as "receipt" | "sku" | "po"); setCorrection(null); reset(); }} className="mt-1 block h-10 rounded-lg border border-line px-3"><option value="receipt">Phiếu nhận / QC</option><option value="sku">Catalog SKU</option><option value="po">Đơn mua hàng PO</option></select></label>
      {kind === "sku" && <label className="text-sm font-semibold">Bước số lượng đã xác nhận<input required disabled={busy} value={step} onChange={event => { setStep(event.target.value); reset(); }} className="mt-1 block h-10 rounded-lg border border-line px-3" /></label>}
      {kind === "po" && <label className="text-sm font-semibold">Điều khoản PO<input disabled={busy} value={terms} onChange={event => { setTerms(event.target.value); reset(); }} className="mt-1 block h-10 rounded-lg border border-line px-3" /></label>}
      <label className="text-sm font-semibold">File CSV<input required disabled={busy} type="file" accept=".csv,text/csv" onChange={event => { setFile(event.target.files?.[0] ?? null); reset(); }} className="mt-1 block max-w-full text-sm" /></label>
      <button disabled={busy} className="h-10 rounded-lg bg-brand-700 px-4 text-sm font-semibold text-white disabled:opacity-50">{busy ? "Đang xử lý…" : "Preview"}</button>
    </form>
    {kind === "po" && <label className="mt-4 block text-sm">Mapping poLineId nguồn → ID dòng PR đã duyệt (JSON)<textarea disabled={busy} value={mapping} onChange={event => { setMapping(event.target.value); reset(); }} className="mt-1 block min-h-20 w-full rounded-lg border border-line p-3 font-mono text-sm" /><span className="mt-1 block text-xs text-muted">Có thể preview khi thiếu mapping/điều khoản; PO sẽ chờ bổ sung. Phiên bản nguồn giữ trong hồ sơ file; PO mới là nháp và chỉ phát hành sau kiểm tra nguồn đã duyệt.</span></label>}
    <p className="mt-3 break-words text-xs text-muted">Header: {kind === "receipt" ? "grnId,qcId,poId,poLineId,skuId,countedQty,acceptedQty,rejectedQty,evidenceRef" : kind === "sku" ? "legalEntityId,skuId,name,uom,serialRequired" : "legalEntityId,vendorId,poId,poVersion,poLineId,warehouseId,skuId,qty,unitPriceMinor,currency"}</p>
    {error && <p role="alert" className="mt-4 rounded-lg bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}{notice && <p role="status" className="mt-4 rounded-lg bg-emerald-50 p-4 text-sm text-emerald-700">{notice}</p>}
    {preview && <><div className="mt-5 grid gap-3 sm:grid-cols-4">{[["Hợp lệ", preview.accepted], ["Trùng", preview.duplicate], ["Lỗi", preview.rejected], ["Chờ bổ sung", preview.pending]].map(([label, count]) => <div key={label} className="rounded-xl border border-line bg-white p-4"><p className="text-sm text-muted">{label}</p><p className="mt-1 text-2xl font-bold">{count}</p></div>)}</div>
      <p className="mt-4 break-all text-xs text-muted">Batch {preview.id} · v{preview.version} · {preview.status} · SHA-256 {preview.checksum}</p>
      {preview.correctionOfBatchId && <p className="mt-2 text-xs text-muted">Bản sửa của {preview.correctionOfBatchId} · {preview.correctionReason}</p>}
      {preview.correctedByBatchId && <button disabled={busy} onClick={() => void run(() => restore(preview.correctedByBatchId!))} className="mt-2 text-sm text-brand-700 underline">Mở batch thay thế</button>}
      {preview.status === "Previewed" && <div className="mt-3 flex flex-wrap gap-3"><button disabled={busy || !canCommit} className="h-10 rounded-lg border border-line bg-white px-3 text-sm" onClick={() => { setCorrection({ id: preview.id, version: preview.version }); setCorrectionReason(""); reset(); }}>Chuẩn bị bản sửa file mới</button><input aria-label="Evidence kiểm tra lại batch" placeholder="Evidence bổ sung mapping / dữ liệu liên quan" value={recheckEvidence} onChange={event => setRecheckEvidence(event.target.value)} className="h-10 min-w-64 flex-1 rounded-lg border border-line px-3 text-sm" /><button disabled={busy || !canCommit || !recheckEvidence.trim()} className="h-10 rounded-lg border border-line bg-white px-3 text-sm" onClick={() => void run(async () => { const result = await revalidateImport(preview, recheckEvidence); setPreview(result); setRows(await getImportRows(result.id)); commitKey.current = ""; })}>Kiểm tra lại bản gốc</button></div>}
      <p className="mt-2 text-xs text-muted">Thống kê theo hồ sơ SKU, PO hoặc GRN/QC, gồm marker trùng. Một hồ sơ nhiều dòng không được ghi nhận một phần.</p>
      <div className="mt-4 flex flex-wrap gap-3"><button disabled={busy || !canCommit || preview.status !== "Previewed" || preview.accepted === 0} onClick={() => void commit()} className="h-10 rounded-lg bg-brand-700 px-4 text-sm font-semibold text-white disabled:opacity-50">Commit hồ sơ hợp lệ</button><button disabled={busy} onClick={() => void download()} className="h-10 rounded-lg border border-line bg-white px-4 text-sm">Tải file lỗi</button></div>
      <div className="mt-5 overflow-x-auto rounded-xl border border-line bg-white"><table className="w-full min-w-[650px] text-left text-sm"><thead className="bg-slate-50"><tr>{["Dòng aggregate", "Source ID", "Kết quả", "Mã lỗi"].map(label => <th key={label} className="p-3">{label}</th>)}</tr></thead><tbody>{rows.map(row => <tr key={row.id} className="border-t border-line"><td className="p-3">{row.rowNumber}</td><td className="max-w-72 break-all p-3">{row.externalId}</td><td className="p-3">{labels[row.status] ?? row.status}</td><td className="p-3">{row.errorCode ?? "—"}</td></tr>)}</tbody></table></div>
    </>}
  </section>;
}
