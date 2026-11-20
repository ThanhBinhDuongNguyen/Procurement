"use client";

import type { ReactNode } from "react";
import { useMemo, useState } from "react";
import { useRouter } from "next/navigation";
import {
  Bell, Building2, ChevronDown, ChevronLeft, ChevronRight, ClipboardList,
  Filter, LayoutList, Menu, MoreHorizontal, Plus, Search, ShoppingBasket,
  SlidersHorizontal, WalletCards, X,
} from "lucide-react";
import { procurementRequests } from "../data/requests";
import { procurementStatuses, type ProcurementStatus } from "../types/procurement";

const statusStyles: Record<ProcurementStatus, string> = {
  "Nháp": "bg-slate-100 text-slate-600",
  "Chờ duyệt": "bg-amber-50 text-amber-700",
  "Đã phát hành": "bg-indigo-50 text-indigo-700",
  "Nhận một phần": "bg-sky-50 text-sky-700",
  "Chờ giao bù": "bg-rose-50 text-rose-700",
};

const formatCurrency = (amount: number) => new Intl.NumberFormat("vi-VN", {
  style: "currency", currency: "VND", maximumFractionDigits: 0,
}).format(amount);

export function ProcurementDashboard() {
  const router = useRouter();
  const [query, setQuery] = useState("");
  const [status, setStatus] = useState<ProcurementStatus | "Tất cả">("Tất cả");
  const [isFilterOpen, setIsFilterOpen] = useState(false);
  const [isSidebarOpen, setIsSidebarOpen] = useState(true);
  const [isMobileSidebarOpen, setIsMobileSidebarOpen] = useState(false);
  const [isPurchaseOpen, setIsPurchaseOpen] = useState(true);
  const [isPayOpen, setIsPayOpen] = useState(false);
  const [toast, setToast] = useState("");
  const [view, setView] = useState<"list" | "compact">("list");

  const visibleRequests = useMemo(() => {
    const normalizedQuery = query.trim().toLocaleLowerCase("vi-VN");
    return procurementRequests.filter((request) => {
      const matchesStatus = status === "Tất cả" || request.status === status;
      const matchesQuery = [request.id, request.description, request.supplier].join(" ")
        .toLocaleLowerCase("vi-VN").includes(normalizedQuery);
      return matchesStatus && matchesQuery;
    });
  }, [query, status]);

  const notify = (message: string) => {
    setToast(message);
    window.setTimeout(() => setToast(""), 2400);
  };

  return (
    <main className="min-h-screen bg-[#f7f7fb] text-[#242530]">
      <ProcurementSidebar activeMenu="requests" expanded={isSidebarOpen} mobileOpen={isMobileSidebarOpen} purchaseOpen={isPurchaseOpen} payOpen={isPayOpen}
        onToggle={() => setIsSidebarOpen((open) => !open)}
        onMobileClose={() => setIsMobileSidebarOpen(false)}
        onOrdersClick={() => router.push("/procurement/orders")}
        onReceiptsClick={() => router.push("/procurement/receipts")}
        onNavigate={(path) => router.push(path)}
        onPurchaseToggle={() => setIsPurchaseOpen((open) => !open)}
        onPayToggle={() => setIsPayOpen((open) => !open)} />

      <div className={`transition-[padding] duration-200 ${isSidebarOpen ? "lg:pl-[250px]" : "lg:pl-[76px]"}`}>
        <header className="sticky top-0 z-10 flex h-[76px] items-center gap-4 border-b border-slate-200 bg-white px-5 sm:px-8">
          <button onClick={() => setIsMobileSidebarOpen(true)} className="rounded-lg p-2 text-slate-500 lg:hidden" aria-label="Mở điều hướng"><Menu size={22} /></button>
          <div className="hidden items-center gap-2 text-sm font-semibold text-slate-700 sm:flex"><span className="grid h-7 w-7 place-items-center rounded-lg bg-violet-50 text-xs font-bold text-violet-700">N</span>NexusOMS</div>
          <label className="mx-auto hidden max-w-[470px] flex-1 items-center gap-2 rounded-xl bg-slate-50 px-4 py-2.5 text-sm text-slate-400 md:flex">
            <Search size={17} /><input className="w-full bg-transparent outline-none placeholder:text-slate-400" placeholder="Tìm PO, PR, nhà cung cấp, SKU..." />
          </label>
          <button onClick={() => notify("Bạn có 6 công việc cần xử lý.")} className="ml-auto flex items-center gap-2 rounded-xl border border-slate-200 px-3 py-2 text-sm font-medium text-slate-700 transition hover:bg-slate-50 sm:px-4">
            <ClipboardList size={18} className="text-violet-600" /><span className="hidden sm:inline">Công việc của tôi</span><span className="grid h-5 min-w-5 place-items-center rounded-full bg-fuchsia-500 px-1 text-[11px] font-bold text-white">6</span>
          </button>
          <button className="grid h-9 w-9 place-items-center rounded-full bg-gradient-to-br from-violet-200 to-amber-100 text-xs font-bold text-violet-800" aria-label="Tài khoản Nguyễn Bình">NB</button>
          <ChevronDown size={16} className="hidden text-slate-400 sm:block" />
        </header>

        <section className="px-5 py-7 sm:px-8 lg:px-11">
          <div className="flex flex-col justify-between gap-5 xl:flex-row xl:items-center">
            <div><p className="mb-1 text-sm font-medium text-violet-600">Procurement</p><h1 className="text-2xl font-bold tracking-tight text-slate-900 sm:text-[28px]">Yêu cầu mua & PO</h1><p className="mt-1 text-sm text-slate-500">Theo dõi yêu cầu mua, đơn đặt hàng và tình trạng nhận hàng.</p></div>
            <div className="flex flex-wrap items-center gap-3">
              <button className="flex items-center gap-2 rounded-xl border border-slate-200 bg-white px-3.5 py-2.5 text-sm font-medium text-slate-700 shadow-sm hover:bg-slate-50"><Building2 size={17} className="text-slate-500" />Nexus Retail VN<ChevronDown size={16} className="text-slate-400" /></button>
              <button onClick={() => router.push("/procurement/requests/new")} className="flex items-center gap-2 rounded-xl bg-[#5547df] px-4 py-2.5 text-sm font-semibold text-white shadow-sm transition hover:bg-[#4638c9]"><Plus size={17} strokeWidth={2.5} />Tạo yêu cầu</button>
              <button className="rounded-xl border border-slate-200 bg-white p-2.5 text-slate-500 shadow-sm hover:bg-slate-50" aria-label="Thêm tuỳ chọn"><MoreHorizontal size={19} /></button>
            </div>
          </div>

          <div className="mt-8 rounded-2xl border border-slate-200 bg-white p-4 shadow-[0_2px_12px_rgba(31,35,60,0.04)] sm:p-5">
            <div className="flex flex-col gap-3 xl:flex-row xl:items-center xl:justify-between">
              <label className="flex h-11 max-w-[480px] flex-1 items-center gap-2 rounded-xl border border-slate-200 px-3 text-sm text-slate-400 focus-within:border-violet-400 focus-within:ring-2 focus-within:ring-violet-100">
                <Search size={18} /><input value={query} onChange={(event) => setQuery(event.target.value)} className="w-full bg-transparent outline-none placeholder:text-slate-400" placeholder="Tìm theo mã, mô tả hoặc nhà cung cấp" />
                {query && <button onClick={() => setQuery("")} aria-label="Xoá tìm kiếm"><X size={17} className="text-slate-400" /></button>}
              </label>
              <div className="flex flex-wrap items-center gap-2">
                <span className="mr-1 text-sm text-slate-500">Hiển thị {visibleRequests.length} kết quả</span>
                <div className="relative"><button onClick={() => setIsFilterOpen((open) => !open)} className="flex h-11 items-center gap-2 rounded-xl border border-slate-200 px-3 text-sm font-medium text-slate-700 hover:bg-slate-50"><Filter size={17} />{status}<ChevronDown size={16} className="text-slate-400" /></button>
                  {isFilterOpen && <div className="absolute right-0 top-12 z-10 w-48 rounded-xl border border-slate-200 bg-white p-1.5 shadow-xl">{["Tất cả", ...procurementStatuses].map((option) => <button key={option} onClick={() => { setStatus(option as ProcurementStatus | "Tất cả"); setIsFilterOpen(false); }} className={`block w-full rounded-lg px-3 py-2 text-left text-sm hover:bg-violet-50 ${status === option ? "bg-violet-50 font-semibold text-violet-700" : "text-slate-700"}`}>{option}</button>)}</div>}
                </div>
                <div className="flex rounded-xl border border-slate-200 p-1"><button onClick={() => setView("list")} className={`rounded-lg p-1.5 ${view === "list" ? "bg-violet-50 text-violet-700" : "text-slate-400"}`} aria-label="Xem dạng danh sách"><LayoutList size={18} /></button><button onClick={() => setView("compact")} className={`rounded-lg p-1.5 ${view === "compact" ? "bg-violet-50 text-violet-700" : "text-slate-400"}`} aria-label="Xem dạng gọn"><SlidersHorizontal size={18} /></button></div>
              </div>
            </div>
            <RequestTable requests={visibleRequests} compact={view === "compact"} onRowAction={(id) => router.push(`/procurement/requests/${id}`)} />
          </div>
        </section>
      </div>
      {isMobileSidebarOpen && <button onClick={() => setIsMobileSidebarOpen(false)} className="fixed inset-0 z-20 bg-slate-900/30 lg:hidden" aria-label="Đóng điều hướng" />}
      {toast && <div role="status" className="fixed bottom-5 left-1/2 z-30 -translate-x-1/2 rounded-xl bg-slate-900 px-4 py-3 text-sm font-medium text-white shadow-xl">{toast}</div>}
      <button className="fixed bottom-5 right-5 grid h-11 w-11 place-items-center rounded-full bg-[#5547df] text-white shadow-lg hover:bg-[#4638c9]" aria-label="Thông báo"><Bell size={19} /></button>
    </main>
  );
}

export function ProcurementSidebar({ activeMenu, expanded, mobileOpen, purchaseOpen, payOpen, onToggle, onMobileClose, onOrdersClick, onReceiptsClick, onNavigate, onPurchaseToggle, onPayToggle }: { activeMenu: "requests" | "orders" | "receipts" | "rfq" | "matching" | "replacements" | "suppliers" | "imports" | "exceptions" | "configuration" | "reports"; expanded: boolean; mobileOpen: boolean; purchaseOpen: boolean; payOpen: boolean; onToggle: () => void; onMobileClose: () => void; onOrdersClick: () => void; onReceiptsClick: () => void; onNavigate: (path: string) => void; onPurchaseToggle: () => void; onPayToggle: () => void }) {
  const collapsed = !expanded;
  return <aside className={`fixed inset-y-0 left-0 z-30 border-r border-slate-200 bg-white transition-all duration-200 ${mobileOpen ? "flex w-[250px] flex-col shadow-2xl" : "hidden"} ${expanded ? "lg:w-[250px]" : "lg:w-[76px]"} lg:flex lg:flex-col`}>
    <div className={`flex h-[76px] items-center border-b border-slate-100 ${expanded ? "justify-between px-5" : "justify-center"}`}><div className="flex items-center gap-3"><span className="grid h-9 w-9 shrink-0 place-items-center rounded-xl bg-[#302e43] text-sm font-bold text-white">N</span>{expanded && <span className="text-sm font-bold text-slate-800">NexusOMS</span>}</div><button onClick={onMobileClose} className="grid h-8 w-8 place-items-center rounded-lg border border-slate-200 text-slate-400 hover:bg-slate-50 lg:hidden" aria-label="Đóng điều hướng"><X size={17} /></button><button onClick={onToggle} className="hidden h-8 w-8 place-items-center rounded-lg border border-slate-200 text-slate-400 hover:bg-slate-50 lg:grid" aria-label={expanded ? "Thu gọn sidebar" : "Mở rộng sidebar"}>{expanded ? <ChevronLeft size={17} /> : <ChevronRight size={17} />}</button></div>
    <nav className="flex-1 overflow-y-auto px-3 py-5" aria-label="Điều hướng chính">
      <SidebarGroup collapsed={collapsed} icon={<ShoppingBasket size={19} />} label="Mua hàng" open={purchaseOpen} onToggle={onPurchaseToggle}>
        <SidebarLink active={activeMenu === "requests"} label="Yêu cầu mua" onClick={() => onNavigate("/procurement/requests")} /><SidebarLink active={activeMenu === "orders"} label="Đơn mua hàng" onClick={onOrdersClick} /><SidebarLink active={activeMenu === "receipts"} label="Phiếu nhận hàng" onClick={onReceiptsClick} /><SidebarLink active={activeMenu === "rfq"} label="RFQ & báo giá" onClick={() => onNavigate("/procurement/rfq")} /><SidebarLink active={activeMenu === "matching"} label="Đối chiếu mua hàng" onClick={() => onNavigate("/procurement/matching")} /><SidebarLink active={activeMenu === "replacements"} label="Giao bù NCC" onClick={() => onNavigate("/procurement/replacements")} /><SidebarLink active={activeMenu === "suppliers"} label="Nhà cung cấp" onClick={() => onNavigate("/procurement/suppliers")} />
      </SidebarGroup>
      <SidebarGroup collapsed={collapsed} icon={<WalletCards size={19} />} label="Vận hành" open={payOpen} onToggle={onPayToggle}>
        <SidebarLink active={activeMenu === "imports"} label="Import & batch" onClick={() => onNavigate("/procurement/imports")} /><SidebarLink active={activeMenu === "exceptions"} label="Ngoại lệ" onClick={() => onNavigate("/procurement/exceptions")} /><SidebarLink active={activeMenu === "configuration"} label="Cấu hình nguồn" onClick={() => onNavigate("/procurement/configuration")} /><SidebarLink active={activeMenu === "reports"} label="Báo cáo" onClick={() => onNavigate("/procurement/reports")} />
      </SidebarGroup>
    </nav>
  </aside>;
}

function SidebarGroup({ icon, label, children, open, collapsed, onToggle }: { icon: ReactNode; label: string; children: ReactNode; open: boolean; collapsed: boolean; onToggle?: () => void }) {
  return (
    <div className="mb-1">
      <button title={collapsed ? label : undefined} onClick={onToggle} className={`flex h-10 w-full items-center rounded-lg text-sm font-medium ${open ? "text-violet-700" : "text-slate-600 hover:bg-slate-50"} ${collapsed ? "justify-center" : "gap-3 px-3"}`}>
        {icon}
        {!collapsed ? <><span>{label}</span><ChevronDown className={`ml-auto transition-transform ${open ? "rotate-180" : ""}`} size={16} /></> : null}
      </button>
      {open && !collapsed && <div className="ml-5 border-l border-slate-200 py-1 pl-3">{children}</div>}
    </div>
  );
}

function SidebarLink({ label, active = false, count, onClick }: { label: string; active?: boolean; count?: string; onClick?: () => void }) {
  return <button onClick={onClick} className={`mb-0.5 flex h-9 w-full items-center rounded-lg px-3 text-left text-sm ${active ? "bg-violet-50 font-semibold text-violet-700" : "text-slate-600 hover:bg-slate-50"}`}><span>{label}</span>{count && <span className="ml-auto rounded-full bg-rose-500 px-1.5 py-0.5 text-[10px] font-bold text-white">{count}</span>}</button>;
}

function RequestTable({ requests, compact, onRowAction }: { requests: typeof procurementRequests; compact: boolean; onRowAction: (id: string) => void }) {
  return <div className="mt-5 overflow-x-auto"><table className={`w-full min-w-[1050px] text-left ${compact ? "text-xs" : "text-sm"}`}><thead className="bg-slate-50 text-xs font-semibold text-slate-500"><tr><th className="w-12 rounded-l-xl px-4 py-4"><input aria-label="Chọn tất cả" type="checkbox" className="h-4 w-4 rounded border-slate-300 accent-violet-600" /></th><th className="px-3 py-4">Mã chứng từ</th><th className="px-3 py-4">Mô tả</th><th className="px-3 py-4">Ngày tạo</th><th className="px-3 py-4 text-center">SKU</th><th className="px-3 py-4">Giá trị</th><th className="px-3 py-4">Nhà cung cấp</th><th className="px-3 py-4">Phòng ban</th><th className="px-3 py-4">Người yêu cầu</th><th className="px-3 py-4">Trạng thái</th><th className="rounded-r-xl px-3 py-4" aria-label="Thao tác" /></tr></thead><tbody>{requests.map((request) => <tr key={request.id} className="border-b border-slate-100 last:border-0 hover:bg-violet-50/35"><td className="px-4 py-4"><input aria-label={`Chọn ${request.id}`} type="checkbox" className="h-4 w-4 rounded border-slate-300 accent-violet-600" /></td><td className="px-3 py-4 font-semibold text-violet-700">{request.id}</td><td className="max-w-[210px] truncate px-3 py-4 text-slate-700">{request.description}</td><td className="whitespace-nowrap px-3 py-4 text-slate-500">{request.createdAt}</td><td className="px-3 py-4 text-center text-slate-600">{request.itemCount}</td><td className="whitespace-nowrap px-3 py-4 font-medium text-slate-700">{formatCurrency(request.amount)}</td><td className="max-w-[150px] truncate px-3 py-4 font-medium text-violet-700">{request.supplier || <span className="font-normal text-slate-400">Chưa chọn</span>}</td><td className="whitespace-nowrap px-3 py-4 text-slate-600">{request.department}</td><td className="px-3 py-4"><div className="flex items-center gap-2 whitespace-nowrap"><span className="grid h-7 w-7 place-items-center rounded-full bg-violet-100 text-[10px] font-bold text-violet-700">{request.requesterInitials}</span>{request.requester}</div></td><td className="px-3 py-4"><span className={`inline-flex whitespace-nowrap rounded-full px-2.5 py-1 text-xs font-semibold ${statusStyles[request.status]}`}>{request.status}</span></td><td className="px-3 py-4"><button onClick={() => onRowAction(request.id)} className="rounded-lg p-1.5 text-slate-400 hover:bg-white hover:text-slate-700" aria-label={`Thao tác ${request.id}`}><MoreHorizontal size={18} /></button></td></tr>)}</tbody></table>{requests.length === 0 && <div className="py-16 text-center text-sm text-slate-500">Không tìm thấy yêu cầu mua hoặc PO phù hợp.</div>}</div>;
}
