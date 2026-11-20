"use client";

import Link from "next/link";
import { useMemo, useState } from "react";
import { ChevronDown, CircleCheck, Filter, MoreHorizontal, Plus, Search, SlidersHorizontal, X } from "lucide-react";
import { purchaseOrders } from "../data/orders";
import { orderStatuses, type OrderStatus } from "../types/order";
import { ProcurementShell } from "./procurement-shell";

const money = (value: number) => new Intl.NumberFormat("vi-VN", { style: "currency", currency: "VND", maximumFractionDigits: 0 }).format(value);
const statusStyle: Record<OrderStatus, string> = {
  "Nháp": "bg-slate-100 text-slate-600",
  "Chờ duyệt": "bg-amber-50 text-amber-700",
  "Đã phát hành": "bg-indigo-50 text-indigo-700",
  "Đã gửi NCC": "bg-emerald-50 text-emerald-700",
  "Nhận một phần": "bg-sky-50 text-sky-700",
  "Đã đóng": "bg-slate-200 text-slate-700",
};

export function OrdersList() {
  const [query, setQuery] = useState("");
  const [selectedStatuses, setSelectedStatuses] = useState<OrderStatus[]>([]);
  const [filterOpen, setFilterOpen] = useState(false);
  const [notice, setNotice] = useState("");
  const orders = useMemo(() => {
    const keyword = query.trim().toLocaleLowerCase("vi-VN");
    return purchaseOrders.filter((order) => {
      const matchesSearch = [order.id, order.requestId, order.description, order.supplier].join(" ").toLocaleLowerCase("vi-VN").includes(keyword);
      return matchesSearch && (selectedStatuses.length === 0 || selectedStatuses.includes(order.status));
    });
  }, [query, selectedStatuses]);

  const toggleStatus = (status: OrderStatus) => setSelectedStatuses((current) => current.includes(status) ? current.filter((item) => item !== status) : [...current, status]);
  const notify = (message: string) => { setNotice(message); window.setTimeout(() => setNotice(""), 2400); };

  return <ProcurementShell>
    <section className="px-5 py-7 sm:px-8 lg:px-11"><div className="flex flex-col justify-between gap-4 xl:flex-row xl:items-center"><div><p className="text-sm font-semibold text-violet-600">Procurement</p><h1 className="mt-1 text-2xl font-bold tracking-tight text-slate-900 sm:text-[28px]">Đơn mua hàng</h1><p className="mt-1 text-sm text-slate-500">Quản lý PO, phát hành cho nhà cung cấp và theo dõi nhận hàng.</p></div><div className="flex flex-wrap gap-3"><button className="flex items-center gap-2 rounded-xl border border-slate-200 bg-white px-3.5 py-2.5 text-sm font-semibold text-slate-700">Nexus Retail VN <ChevronDown size={16} /></button><button onClick={() => notify("Tạo PO sẽ dùng PR đã được duyệt ở giai đoạn tiếp theo.")} className="flex items-center gap-2 rounded-xl bg-[#5547df] px-4 py-2.5 text-sm font-semibold text-white hover:bg-[#4638c9]"><Plus size={17} />Tạo PO</button><button className="rounded-xl border border-slate-200 bg-white p-2.5 text-slate-500"><MoreHorizontal size={19} /></button></div></div>
      <div className="mt-8 rounded-2xl border border-slate-200 bg-white p-4 shadow-sm sm:p-5"><div className="flex flex-col justify-between gap-3 xl:flex-row xl:items-center"><label className="flex h-11 max-w-[480px] flex-1 items-center gap-2 rounded-xl border border-slate-200 px-3 text-sm text-slate-400 focus-within:border-violet-400"><Search size={18} /><input value={query} onChange={(e) => setQuery(e.target.value)} placeholder="Tìm mã PO, PR, mô tả hoặc nhà cung cấp" className="w-full bg-transparent outline-none" />{query && <button onClick={() => setQuery("")} aria-label="Xoá tìm kiếm"><X size={17} /></button>}</label><div className="flex items-center gap-2"><span className="mr-1 text-sm text-slate-500">{orders.length} PO</span><div className="relative"><button onClick={() => setFilterOpen((open) => !open)} className="flex h-11 items-center gap-2 rounded-xl border border-slate-200 px-3 text-sm font-semibold text-slate-700"><Filter size={17} />{selectedStatuses.length ? `${selectedStatuses.length} trạng thái` : "Tất cả"}<ChevronDown size={16} /></button>{filterOpen && <div className="absolute right-0 top-12 z-20 w-60 rounded-xl border border-slate-200 bg-white p-2 shadow-xl"><button onClick={() => setSelectedStatuses([])} className="flex w-full items-center gap-2 rounded-lg px-3 py-2 text-left text-sm hover:bg-violet-50"><span className={`h-4 w-4 rounded border ${selectedStatuses.length === 0 ? "border-violet-600 bg-violet-600" : "border-slate-300"}`} />Tất cả trạng thái</button>{orderStatuses.map((status) => <button key={status} onClick={() => toggleStatus(status)} className="flex w-full items-center gap-2 rounded-lg px-3 py-2 text-left text-sm hover:bg-violet-50"><span className={`grid h-4 w-4 place-items-center rounded border ${selectedStatuses.includes(status) ? "border-violet-600 bg-violet-600 text-white" : "border-slate-300"}`}>{selectedStatuses.includes(status) && "✓"}</span>{status}</button>)}</div>}</div><button className="grid h-11 w-11 place-items-center rounded-xl border border-slate-200 text-slate-500"><SlidersHorizontal size={18} /></button></div></div>
        <div className="mt-5 overflow-x-auto"><table className="w-full min-w-[1180px] text-left text-sm"><thead className="bg-slate-50 text-xs font-semibold text-slate-500"><tr><th className="rounded-l-xl px-4 py-4"><input type="checkbox" aria-label="Chọn tất cả" className="h-4 w-4 accent-violet-600" /></th><th className="px-3 py-4">Mã PO</th><th className="px-3 py-4">Mã PR</th><th className="px-3 py-4">Ngày phát hành</th><th className="px-3 py-4">Người tạo</th><th className="px-3 py-4">Mô tả</th><th className="px-3 py-4">Nhà cung cấp</th><th className="px-3 py-4 text-right">Giá trị</th><th className="px-3 py-4 text-right">Đã hoá đơn</th><th className="px-3 py-4 text-right">Còn lại</th><th className="px-3 py-4">Phòng ban</th><th className="px-3 py-4">Trạng thái</th><th className="px-3 py-4">Đồng bộ</th><th className="rounded-r-xl px-3 py-4" /></tr></thead><tbody>{orders.map((order) => <tr key={order.id} className="border-b border-slate-100 hover:bg-violet-50/30"><td className="px-4 py-4"><input type="checkbox" aria-label={`Chọn ${order.id}`} className="h-4 w-4 accent-violet-600" /></td><td className="px-3 py-4 font-bold text-violet-700"><Link href={`/procurement/orders/${order.id}`}>{order.id}</Link></td><td className="px-3 py-4 font-semibold text-violet-700">{order.requestId}</td><td className="whitespace-nowrap px-3 py-4 text-slate-500">{order.orderDate}</td><td className="whitespace-nowrap px-3 py-4"><span className="mr-2 inline-grid h-7 w-7 place-items-center rounded-full bg-violet-100 text-[10px] font-bold text-violet-700">{order.createdBy.split(" ").map((word) => word[0]).join("")}</span>{order.createdBy}</td><td className="max-w-52 truncate px-3 py-4 text-slate-600">{order.description}</td><td className="px-3 py-4 font-semibold text-violet-700">{order.supplier}</td><td className="px-3 py-4 text-right font-medium">{money(order.amount)}</td><td className="px-3 py-4 text-right text-slate-600">{money(order.invoiced)}</td><td className="px-3 py-4 text-right text-slate-600">{money(order.amount - order.invoiced)}</td><td className="px-3 py-4 text-slate-600">{order.department}</td><td className="px-3 py-4"><span className={`whitespace-nowrap rounded-full px-2.5 py-1 text-xs font-bold ${statusStyle[order.status]}`}>{order.status}</span></td><td className="px-3 py-4">{order.syncStatus === "Đã đồng bộ" ? <CircleCheck size={19} className="text-emerald-500" /> : <span className="text-xs text-amber-600">Chờ</span>}</td><td className="px-3 py-4"><button className="rounded-lg p-1.5 text-slate-400 hover:bg-white"><MoreHorizontal size={18} /></button></td></tr>)}</tbody></table>{orders.length === 0 && <p className="py-14 text-center text-sm text-slate-400">Không tìm thấy PO phù hợp.</p>}</div></div></section>{notice && <div className="fixed bottom-5 left-1/2 -translate-x-1/2 rounded-xl bg-slate-900 px-4 py-3 text-sm font-medium text-white">{notice}</div>}</ProcurementShell>;
}
