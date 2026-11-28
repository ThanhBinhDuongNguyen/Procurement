"use client";

import { X } from "lucide-react";
import { useState } from "react";
import type { LineItem } from "../types/line-item";

type LineItemDrawerProps = {
  item: LineItem | null;
  nextLineNumber: number;
  onClose: () => void;
  onSave: (item: LineItem) => void;
};

const emptyItem = (): Omit<LineItem, "id" | "lineNumber"> => ({
  itemName: "",
  description: "",
  supplier: "",
  unitPrice: 0,
  quantity: 1,
  uom: "EA",
  category: "Office Supplies",
  account: "15-Office Expenses",
  itemType: "Vật tư",
  supplierItemNumber: "",
  projectCode: "",
  className: "Office Supplies",
  notes: "",
});

const formValues = (item: LineItem): Omit<LineItem, "id" | "lineNumber"> => ({
  itemName: item.itemName,
  description: item.description,
  supplier: item.supplier,
  unitPrice: item.unitPrice,
  quantity: item.quantity,
  uom: item.uom,
  category: item.category,
  account: item.account,
  itemType: item.itemType,
  supplierItemNumber: item.supplierItemNumber,
  projectCode: item.projectCode,
  className: item.className,
  notes: item.notes,
});

export function LineItemDrawer({ item, nextLineNumber, onClose, onSave }: LineItemDrawerProps) {
  const [form, setForm] = useState<Omit<LineItem, "id" | "lineNumber">>(() => item ? formValues(item) : emptyItem());
  const [error, setError] = useState("");
  const isEditing = Boolean(item);

  const update = <K extends keyof typeof form>(key: K, value: (typeof form)[K]) => {
    setForm((current) => ({ ...current, [key]: value }));
  };

  const save = (addAnother: boolean) => {
    if (!form.description.trim() || form.quantity <= 0 || form.unitPrice < 0 || !form.uom || !form.category || !form.account) {
      setError("Kiểm tra mô tả, số lượng, UOM, category và account trước khi lưu.");
      return;
    }
    onSave({ ...form, id: item?.id ?? crypto.randomUUID(), lineNumber: item?.lineNumber ?? nextLineNumber });
    if (addAnother) {
      setForm(emptyItem());
      setError("");
      return;
    }
    onClose();
  };

  return (
    <div className="fixed inset-0 z-40">
      <button onClick={onClose} aria-label="Đóng drawer" className="absolute inset-0 bg-slate-900/25" />
      <aside className="absolute inset-y-0 right-0 flex w-full max-w-[640px] flex-col bg-white shadow-2xl">
        <header className="flex items-center justify-between border-b border-slate-200 px-7 py-5">
          <div><p className="text-xs font-semibold uppercase tracking-[0.14em] text-brand-600">Line item</p><h2 className="mt-1 text-xl font-bold text-slate-900">{isEditing ? "Cập nhật line item" : "Thêm line item"}</h2></div>
          <button onClick={onClose} className="rounded-lg p-2 text-slate-400 hover:bg-slate-100 hover:text-slate-700" aria-label="Đóng"><X size={22} /></button>
        </header>
        <div className="flex-1 overflow-y-auto px-7 py-6">
          <p className="mb-5 rounded-xl bg-brand-50 px-4 py-3 text-sm text-brand-800">Nhập thủ công thông tin hàng hóa. Các trường có dấu <span className="font-bold text-rose-500">*</span> là bắt buộc.</p>
          <div className="grid gap-x-5 gap-y-4 sm:grid-cols-2">
            <Field label="Tên item"><input value={form.itemName} onChange={(e) => update("itemName", e.target.value)} placeholder="VD: Màn hình 24 inch" /></Field>
            <Field label="Mô tả" required><input value={form.description} onChange={(e) => update("description", e.target.value)} placeholder="Mô tả chi tiết hàng hoá" /></Field>
            <Field label="Nhà cung cấp"><input value={form.supplier} onChange={(e) => update("supplier", e.target.value)} placeholder="Nhập tên nhà cung cấp" /></Field>
            <Field label="Đơn giá dự kiến"><input value={form.unitPrice || ""} onChange={(e) => update("unitPrice", Number(e.target.value))} type="number" min="0" placeholder="0" /></Field>
            <Field label="Số lượng" required><input value={form.quantity} onChange={(e) => update("quantity", Number(e.target.value))} type="number" min="0.01" step="0.01" /></Field>
            <Field label="UOM" required><select value={form.uom} onChange={(e) => update("uom", e.target.value)}><option>EA</option><option>BOX</option><option>KG</option><option>PCS</option></select></Field>
            <Field label="Category" required><select value={form.category} onChange={(e) => update("category", e.target.value)}><option>Office Supplies</option><option>Packaging</option><option>IT Equipment</option><option>Warehouse Supplies</option></select></Field>
            <Field label="Account / Cost center" required><select value={form.account} onChange={(e) => update("account", e.target.value)}><option>15-Office Expenses</option><option>21-Warehouse Operations</option><option>31-IT Equipment</option></select></Field>
            <Field label="Loại item" required><select value={form.itemType} onChange={(e) => update("itemType", e.target.value)}><option>Vật tư</option><option>Thiết bị</option><option>Dịch vụ</option></select></Field>
            <Field label="Mã item nhà cung cấp"><input value={form.supplierItemNumber} onChange={(e) => update("supplierItemNumber", e.target.value)} placeholder="Mã NCC" /></Field>
            <Field label="Project code"><input value={form.projectCode} onChange={(e) => update("projectCode", e.target.value)} placeholder="Không bắt buộc" /></Field>
            <Field label="Class"><select value={form.className} onChange={(e) => update("className", e.target.value)}><option>Office Supplies</option><option>Operations</option><option>Technology</option></select></Field>
            <div className="sm:col-span-2"><Field label="Ghi chú"><textarea value={form.notes} onChange={(e) => update("notes", e.target.value)} rows={3} placeholder="Thông tin cần lưu ý cho người duyệt" /></Field></div>
          </div>
          {error && <p role="alert" className="mt-4 rounded-lg bg-rose-50 px-3 py-2 text-sm text-rose-700">{error}</p>}
        </div>
        <footer className="flex flex-wrap justify-end gap-3 border-t border-slate-200 bg-slate-50 px-7 py-5">
          <button onClick={() => { setForm(item ? formValues(item) : emptyItem()); setError(""); }} className="rounded-xl border border-slate-200 bg-white px-4 py-2.5 text-sm font-semibold text-slate-700 hover:bg-slate-50">Reset</button>
          {!isEditing && <button onClick={() => save(true)} className="rounded-xl border border-slate-200 bg-white px-4 py-2.5 text-sm font-semibold text-slate-700 hover:bg-slate-50">Lưu & thêm dòng</button>}
          <button onClick={() => save(false)} className="rounded-xl bg-[var(--brand)] px-5 py-2.5 text-sm font-semibold text-white hover:bg-[var(--brand-hover)]">{isEditing ? "Cập nhật item" : "Thêm item"}</button>
        </footer>
      </aside>
    </div>
  );
}

function Field({ label, required = false, children }: { label: string; required?: boolean; children: React.ReactNode }) {
  return <label className="block text-sm font-semibold text-slate-700"><span className="mb-1.5 block">{label}{required && <span className="ml-1 text-rose-500">*</span>}</span><div className="[&_input]:h-11 [&_input]:w-full [&_input]:rounded-lg [&_input]:border [&_input]:border-slate-200 [&_input]:px-3 [&_input]:text-sm [&_input]:font-normal [&_input]:outline-none [&_input:focus]:border-brand-400 [&_input:focus]:ring-2 [&_input:focus]:ring-brand-100 [&_select]:h-11 [&_select]:w-full [&_select]:rounded-lg [&_select]:border [&_select]:border-slate-200 [&_select]:bg-white [&_select]:px-3 [&_select]:text-sm [&_select]:font-normal [&_textarea]:w-full [&_textarea]:rounded-lg [&_textarea]:border [&_textarea]:border-slate-200 [&_textarea]:p-3 [&_textarea]:text-sm [&_textarea]:font-normal">{children}</div></label>;
}
