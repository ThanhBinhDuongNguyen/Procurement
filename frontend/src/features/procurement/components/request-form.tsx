"use client";

import { useRouter } from "next/navigation";
import { useMemo, useState } from "react";
import { useDispatch, useSelector } from "react-redux";
import {
  ArrowLeft, BadgeDollarSign, Building2, ChevronDown, CircleHelp, FileText, FolderOpen,
  MessageSquare, MoreHorizontal, PackagePlus, Plus, Send, Trash2, Upload,
} from "lucide-react";
import type { AppDispatch, RootState } from "@/app/store";
import { addLineItem, removeLineItem, setRequestStatus, updateLineItem } from "../store/request-draft-slice";
import type { LineItem } from "../types/line-item";
import { LineItemDrawer } from "./line-item-drawer";

const budgetLimit = 150_000_000;
const money = (value: number) => new Intl.NumberFormat("vi-VN", { style: "currency", currency: "VND", maximumFractionDigits: 0 }).format(value);
const fieldClass = "h-11 w-full rounded-lg border border-slate-200 bg-white px-3 text-sm text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-brand-400 focus:ring-2 focus:ring-brand-100";

export function RequestForm() {
  const router = useRouter();
  const dispatch = useDispatch<AppDispatch>();
  const { lineItems, status } = useSelector((state: RootState) => state.requestDraft);
  const [description, setDescription] = useState("");
  const [costCenter, setCostCenter] = useState("21-Warehouse Operations");
  const [needBy, setNeedBy] = useState("2026-11-30");
  const [urgent, setUrgent] = useState(false);
  const [drawer, setDrawer] = useState<LineItem | "create" | null>(null);
  const [isAdditionalOpen, setIsAdditionalOpen] = useState(false);
  const [comment, setComment] = useState("");
  const [comments, setComments] = useState<string[]>([]);
  const [notice, setNotice] = useState("");
  const [validationError, setValidationError] = useState("");

  const total = useMemo(() => lineItems.reduce((sum, item) => sum + item.quantity * item.unitPrice, 0), [lineItems]);
  const remainingBudget = budgetLimit - total;
  const budgetPercentage = Math.min((total / budgetLimit) * 100, 100);

  const toast = (message: string) => {
    setNotice(message);
    window.setTimeout(() => setNotice(""), 2600);
  };

  const saveLineItem = (item: LineItem) => {
    if (lineItems.some((line) => line.id === item.id)) dispatch(updateLineItem(item));
    else dispatch(addLineItem(item));
    toast(`Đã lưu Line ${item.lineNumber}.`);
  };

  const submitForApproval = () => {
    if (!description.trim() || !costCenter || !needBy || lineItems.length === 0) {
      setValidationError("Cần có mô tả, cost center, ngày cần hàng và ít nhất một line item trước khi gửi duyệt.");
      return;
    }
    if (remainingBudget < 0) {
      setValidationError("Tổng giá trị request vượt quá ngân sách còn lại.");
      return;
    }
    setValidationError("");
    dispatch(setRequestStatus("Chờ duyệt"));
    toast("Đã gửi yêu cầu mua để phê duyệt.");
  };

  const addComment = () => {
    if (!comment.trim()) return;
    setComments((current) => [...current, comment.trim()]);
    setComment("");
  };

  return (
    <main className="min-h-dvh bg-[var(--canvas)] text-slate-800">
      <aside className="fixed inset-y-0 left-0 hidden w-[76px] flex-col items-center border-r border-slate-200 bg-white py-5 lg:flex">
        <span className="grid h-9 w-9 place-items-center rounded-xl bg-[var(--brand)] text-sm font-bold text-white">N</span>
        <div className="mt-10 flex flex-col gap-5 text-slate-400"><FileText size={19} className="text-brand-600" /><FolderOpen size={19} /><Building2 size={19} /></div>
      </aside>
      <div className="lg:pl-[76px]">
        <header className="sticky top-0 z-10 flex h-[76px] items-center justify-between border-b border-slate-200 bg-white px-5 sm:px-8">
          <div className="flex items-center gap-3 text-sm"><button onClick={() => router.push("/")} className="rounded-lg p-2 text-slate-500 hover:bg-slate-100" aria-label="Quay lại"><ArrowLeft size={19} /></button><span className="hidden text-slate-400 sm:inline">Mua hàng</span><span className="hidden text-slate-300 sm:inline">/</span><span className="font-semibold text-slate-700">Tạo yêu cầu mua</span></div>
          <div className="flex items-center gap-3"><span className={`rounded-full px-3 py-1.5 text-xs font-bold ${status === "Nháp" ? "bg-slate-100 text-slate-600" : "bg-amber-50 text-amber-700"}`}>{status}</span><button className="rounded-xl border border-slate-200 p-2.5 text-slate-500 hover:bg-slate-50"><MoreHorizontal size={19} /></button></div>
        </header>

        <section className="mx-auto max-w-[1600px] px-5 py-7 sm:px-8 lg:px-10">
          <div className="mb-6 flex flex-col gap-2 sm:flex-row sm:items-end sm:justify-between"><div><p className="text-sm font-semibold text-brand-600">Procurement / PR-202</p><h1 className="mt-1 text-2xl font-bold tracking-tight text-slate-900">Tạo yêu cầu mua</h1></div><p className="text-sm text-slate-500">Người tạo: Nguyễn Bình · 20 thg 11, 2026</p></div>
          <div className="grid grid-cols-2 gap-3 rounded-xl border border-slate-200 bg-white p-4 shadow-sm sm:grid-cols-4 xl:grid-cols-5"><Summary label="Trạng thái" value={status} /><Summary label="Ngày tạo" value="20 thg 11, 2026" /><Summary label="Người tạo" value="Nguyễn Bình" /><Summary label="Số line" value={String(lineItems.length)} /><Summary label="Tổng giá trị" value={money(total)} /></div>

          <div className="mt-6 rounded-xl border border-slate-200 bg-white shadow-sm">
            <SectionTitle icon={<FileText size={18} />} title="Yêu cầu mua" />
            <div className="grid gap-5 p-5 md:grid-cols-2 xl:grid-cols-3">
              <label className="md:col-span-2 xl:col-span-3"><Label text="Mô tả / mục đích mua" required /><input value={description} onChange={(e) => setDescription(e.target.value)} className={fieldClass} placeholder="VD: Bổ sung vật tư đóng gói cho kho HCM" /></label>
              <SelectField label="Đơn vị kinh doanh" required value="Nexus Retail VN" options={["Nexus Retail VN"]} />
              <SelectField label="Loại yêu cầu" required value="Tiêu chuẩn" options={["Tiêu chuẩn", "Khẩn cấp"]} />
              <SelectField label="Phòng ban" value="Kho vận" options={["Kho vận", "Vận hành", "Kinh doanh", "Tài chính"]} />
              <SelectField label="Cost center" required value={costCenter} onChange={setCostCenter} options={["21-Warehouse Operations", "15-Office Expenses", "31-IT Equipment"]} />
              <label><Label text="Ngày cần hàng" required /><input value={needBy} onChange={(e) => setNeedBy(e.target.value)} type="date" className={fieldClass} /></label>
              <SelectField label="Kho nhận hàng" required value="Kho HCM" options={["Kho HCM", "Kho Hà Nội"]} />
              <div className="flex items-end gap-7 pb-2"><Toggle checked={urgent} onChange={setUrgent} label="Yêu cầu khẩn" /><Toggle checked={false} onChange={() => toast("Blanket requisition chưa thuộc phạm vi prototype.")} label="Blanket requisition" /></div>
              <div className="xl:col-span-3"><Label text="Tài liệu minh chứng" /><button onClick={() => toast("Upload file là UI mock trong prototype.")} className="mt-1 flex items-center gap-2 rounded-xl border border-dashed border-brand-300 bg-brand-50/50 px-4 py-3 text-sm font-semibold text-brand-700 hover:bg-brand-50"><Upload size={17} />Tải tài liệu lên</button></div>
            </div>
          </div>

          <div className="mt-6 rounded-xl border border-slate-200 bg-white shadow-sm">
            <div className="flex flex-wrap items-center justify-between gap-3 border-b border-slate-200 px-5 py-4"><SectionTitle icon={<PackagePlus size={18} />} title="Line items" compact /><button disabled={status !== "Nháp"} onClick={() => setDrawer("create")} className="flex items-center gap-2 rounded-xl bg-[var(--brand)] px-4 py-2.5 text-sm font-semibold text-white hover:bg-[var(--brand-hover)] disabled:cursor-not-allowed disabled:bg-slate-300"><Plus size={17} />Thêm line item</button></div>
            <LineItemsTable items={lineItems} canEdit={status === "Nháp"} onEdit={setDrawer} onDelete={(id) => { dispatch(removeLineItem(id)); toast("Đã xoá line item."); }} />
          </div>

          <div className="mt-6 overflow-hidden rounded-xl border border-slate-200 bg-white shadow-sm"><button onClick={() => setIsAdditionalOpen((open) => !open)} className="flex w-full items-center justify-between px-5 py-4 text-left"><span className="flex items-center gap-3 text-sm font-bold text-slate-800"><CircleHelp size={18} className="text-slate-400" />Thông tin bổ sung</span><ChevronDown className={`text-slate-400 transition-transform ${isAdditionalOpen ? "rotate-180" : ""}`} size={18} /></button>{isAdditionalOpen && <div className="border-t border-slate-200 p-5"><textarea className="min-h-24 w-full rounded-xl border border-slate-200 p-3 text-sm outline-none focus:border-brand-400" placeholder="Ghi chú bổ sung cho người duyệt" /></div>}</div>

          <div className="mt-6 grid gap-6 xl:grid-cols-[1.05fr_.95fr]"><section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm"><SectionTitle icon={<BadgeDollarSign size={18} />} title="Ngân sách" compact /><div className="mt-5"><SelectField label="Budget value" required value="Kho vận tháng 11" options={["Kho vận tháng 11"]} /></div><div className="mt-6 grid grid-cols-2 gap-5 sm:grid-cols-4"><BudgetMetric label="Khả dụng" value={money(budgetLimit)} tone="text-emerald-600" /><BudgetMetric label="Yêu cầu" value={money(total)} /><BudgetMetric label="Áp dụng" value={money(total)} /><BudgetMetric label="Còn lại sau mua" value={money(remainingBudget)} tone={remainingBudget < 0 ? "text-rose-600" : "text-slate-800"} /></div><div className="mt-6"><div className="mb-2 flex justify-between text-sm font-semibold text-slate-600"><span>Ngân sách tháng</span><span>{money(total)} / {money(budgetLimit)}</span></div><div className="h-2.5 overflow-hidden rounded-full bg-slate-100"><div className={`h-full rounded-full ${remainingBudget < 0 ? "bg-rose-500" : "bg-emerald-500"}`} style={{ width: `${budgetPercentage}%` }} /></div></div></section>
            <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm"><SectionTitle icon={<MessageSquare size={18} />} title="Bình luận" compact /><div className="mt-5 space-y-3">{comments.length === 0 ? <p className="rounded-xl bg-slate-50 py-7 text-center text-sm text-slate-400">Chưa có bình luận.</p> : comments.map((item, index) => <div key={`${item}-${index}`} className="rounded-xl bg-brand-50 p-3 text-sm text-slate-700">{item}</div>)}</div><div className="mt-4 flex gap-2"><input value={comment} onChange={(e) => setComment(e.target.value)} onKeyDown={(e) => { if (e.key === "Enter") addComment(); }} className={fieldClass} placeholder="Viết bình luận" /><button onClick={addComment} className="grid h-11 w-11 shrink-0 place-items-center rounded-xl bg-[var(--brand)] text-white hover:bg-[var(--brand-hover)]" aria-label="Gửi bình luận"><Send size={17} /></button></div></section></div>

          {validationError && <p role="alert" className="mt-5 rounded-xl bg-rose-50 px-4 py-3 text-sm font-medium text-rose-700">{validationError}</p>}
          <div className="mt-8 flex flex-col-reverse justify-center gap-3 border-t border-slate-200 py-7 sm:flex-row"><button onClick={() => { dispatch(setRequestStatus("Nháp")); toast("Đã lưu nháp. Đang quay về dashboard..."); window.setTimeout(() => router.push("/"), 700); }} className="rounded-xl border border-slate-200 bg-white px-6 py-3 text-sm font-semibold text-slate-700 hover:bg-slate-50">Lưu nháp</button><button onClick={submitForApproval} disabled={status !== "Nháp"} className="flex items-center justify-center gap-2 rounded-xl bg-[var(--brand)] px-6 py-3 text-sm font-semibold text-white hover:bg-[var(--brand-hover)] disabled:cursor-not-allowed disabled:bg-slate-300"><Send size={17} />Gửi duyệt</button></div>
        </section>
      </div>
      {drawer && <LineItemDrawer item={drawer === "create" ? null : drawer} nextLineNumber={lineItems.length + 1} onClose={() => setDrawer(null)} onSave={saveLineItem} />}
      {notice && <div role="status" className="fixed bottom-5 left-1/2 z-50 -translate-x-1/2 rounded-xl bg-slate-900 px-4 py-3 text-sm font-medium text-white shadow-xl">{notice}</div>}
    </main>
  );
}

function Label({ text, required = false }: { text: string; required?: boolean }) { return <span className="mb-1.5 block text-sm font-semibold text-slate-700">{text}{required && <span className="ml-1 text-rose-500">*</span>}</span>; }
function SelectField({ label, required = false, value, options, onChange }: { label: string; required?: boolean; value: string; options: string[]; onChange?: (value: string) => void }) { return <label><Label text={label} required={required} /><select value={value} onChange={(e) => onChange?.(e.target.value)} className={fieldClass}>{options.map((option) => <option key={option}>{option}</option>)}</select></label>; }
function Toggle({ checked, onChange, label }: { checked: boolean; onChange: (checked: boolean) => void; label: string }) { return <label className="flex cursor-pointer items-center gap-2 text-sm font-medium text-slate-600"><button onClick={() => onChange(!checked)} type="button" className={`relative h-5 w-9 rounded-full transition ${checked ? "bg-brand-600" : "bg-slate-200"}`}><span className={`absolute top-0.5 h-4 w-4 rounded-full bg-white shadow transition ${checked ? "left-[18px]" : "left-0.5"}`} /></button>{label}</label>; }
function SectionTitle({ icon, title, compact = false }: { icon: React.ReactNode; title: string; compact?: boolean }) { return <div className={compact ? "flex items-center gap-2" : "flex items-center gap-2 border-b border-slate-200 px-5 py-4"}><span className="text-brand-600">{icon}</span><h2 className="text-base font-bold text-slate-800">{title}</h2></div>; }
function Summary({ label, value }: { label: string; value: string }) { return <div><p className="text-xs font-semibold uppercase tracking-wide text-slate-400">{label}</p><p className="mt-1 text-sm font-bold text-slate-700">{value}</p></div>; }
function BudgetMetric({ label, value, tone = "text-slate-800" }: { label: string; value: string; tone?: string }) { return <div><p className="text-xs font-semibold text-slate-400">{label}</p><p className={`mt-1 text-sm font-bold ${tone}`}>{value}</p></div>; }

function LineItemsTable({ items, canEdit, onEdit, onDelete }: { items: LineItem[]; canEdit: boolean; onEdit: (item: LineItem) => void; onDelete: (id: string) => void }) {
  return <div className="overflow-x-auto"><table className="w-full min-w-[1060px] text-left text-sm"><thead className="bg-slate-50 text-xs font-semibold text-slate-500"><tr><th className="px-5 py-4">Line</th><th className="px-3 py-4">Account</th><th className="px-3 py-4">Loại</th><th className="px-3 py-4">Tên item</th><th className="px-3 py-4">Mô tả</th><th className="px-3 py-4">Nhà cung cấp</th><th className="px-3 py-4 text-right">SL</th><th className="px-3 py-4 text-right">Đơn giá</th><th className="px-3 py-4 text-right">Tổng</th><th className="px-5 py-4" /></tr></thead><tbody>{items.length === 0 ? <tr><td colSpan={10} className="px-5 py-14 text-center text-sm text-slate-400">Chưa có line item. Nhấn “Thêm line item” để bắt đầu.</td></tr> : items.map((item) => <tr key={item.id} className="border-t border-slate-100 hover:bg-brand-50/30"><td className="px-5 py-4"><button disabled={!canEdit} onClick={() => onEdit(item)} className="font-bold text-brand-700 underline-offset-2 hover:underline disabled:text-slate-400">{item.lineNumber}</button></td><td className="px-3 py-4 text-slate-600">{item.account}</td><td className="px-3 py-4 text-slate-600">{item.itemType}</td><td className="max-w-40 truncate px-3 py-4 font-medium text-slate-800">{item.itemName || "—"}</td><td className="max-w-56 truncate px-3 py-4 text-slate-600">{item.description}</td><td className="px-3 py-4 text-brand-700">{item.supplier || "—"}</td><td className="px-3 py-4 text-right text-slate-600">{item.quantity} {item.uom}</td><td className="px-3 py-4 text-right text-slate-600">{money(item.unitPrice)}</td><td className="px-3 py-4 text-right font-bold text-slate-800">{money(item.quantity * item.unitPrice)}</td><td className="px-5 py-4 text-right"><button disabled={!canEdit} onClick={() => onDelete(item.id)} className="rounded-lg p-2 text-slate-400 hover:bg-rose-50 hover:text-rose-600 disabled:hidden" aria-label={`Xoá line ${item.lineNumber}`}><Trash2 size={17} /></button></td></tr>)}</tbody></table></div>;
}
