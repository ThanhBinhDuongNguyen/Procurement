"use client";

import { usePathname, useRouter } from "next/navigation";
import { useState, type ReactNode } from "react";
import { ChevronDown, ClipboardList, Menu, Search } from "lucide-react";
import { ProcurementSidebar } from "./procurement-dashboard";
import { ApiSession } from "./api-session";
import { useDispatch, useSelector } from "react-redux";
import { type RootState } from "@/app/store";
import { toggleSidebar, togglePurchase, toggleOperations } from "@/app/navigation-slice";

export function ProcurementShell({ children }: { children: ReactNode }) {
  const pathname = usePathname();
  const router = useRouter();
  const dispatch = useDispatch();
  const { expanded, purchaseOpen, operationsOpen: payOpen } = useSelector((state: RootState) => state.navigation);
  const activeEntity = useSelector((state: RootState) => state.procurementScope.legalEntityId);
  const [mobileOpen, setMobileOpen] = useState(false);
  const [role, setRole] = useState("Buyer");
  const activeMenu = pathname.includes("/orders") ? "orders"
    : pathname.includes("/receipts") ? "receipts"
      : pathname.includes("/rfq") ? "rfq"
        : pathname.includes("/matching") ? "matching"
          : pathname.includes("/replacements") ? "replacements"
            : pathname.includes("/suppliers") ? "suppliers"
              : pathname.includes("/imports") ? "imports"
                : pathname.includes("/exceptions") ? "exceptions"
                  : pathname.includes("/configuration") ? "configuration"
                    : pathname.includes("/reports") ? "reports"
                      : "requests";

  return <main className="procurement-page min-h-dvh bg-[var(--canvas)] text-slate-800">

    <ProcurementSidebar activeMenu={activeMenu} expanded={expanded} mobileOpen={mobileOpen} purchaseOpen={purchaseOpen} payOpen={payOpen}
      onToggle={() => dispatch(toggleSidebar())} onMobileClose={() => setMobileOpen(false)} onOrdersClick={() => { setMobileOpen(false); router.push("/procurement/orders"); }} onReceiptsClick={() => { setMobileOpen(false); router.push("/procurement/receipts"); }} onNavigate={(path) => { setMobileOpen(false); router.push(path); }}
      onPurchaseToggle={() => dispatch(togglePurchase())} onPayToggle={() => dispatch(toggleOperations())} />
    <div className={`transition-[padding] duration-200 ${expanded ? "lg:pl-[240px]" : "lg:pl-[72px]"}`}>
      <header className="sticky top-0 z-20 flex h-16 items-center gap-4 border-b border-slate-200 bg-white px-5 sm:px-8">
        <button aria-label="Mở điều hướng" className="grid h-10 w-10 place-items-center rounded-lg border border-slate-200 text-slate-600 lg:hidden" onClick={() => setMobileOpen(true)}><Menu size={19} /></button>
        {process.env.NEXT_PUBLIC_PROCUREMENT_MODE === "api" ? <span className="hidden flex-1 text-sm font-semibold text-slate-500 md:block">Procurement · Mua hàng và nghĩa vụ nhà cung cấp</span> : <label className="hidden max-w-[470px] flex-1 items-center gap-2 rounded-xl bg-slate-50 px-4 py-2.5 text-sm text-slate-400 md:flex"><Search size={17} /><input className="w-full bg-transparent outline-none" placeholder="Tìm PO, PR, nhà cung cấp..." /></label>}
        {process.env.NEXT_PUBLIC_PROCUREMENT_MODE === "api" ? <ApiSession /> : <select aria-label="Vai trò demo" value={role} onChange={(event) => setRole(event.target.value)} className="hidden h-10 rounded-xl border border-brand-200 bg-brand-50 px-2 text-xs font-bold text-brand-700 sm:block"><option>Requester</option><option>Buyer</option><option>Approver</option><option>Warehouse / QC</option><option>AP</option><option>Admin</option></select>}
        {process.env.NEXT_PUBLIC_PROCUREMENT_MODE === "api" ? <button onClick={() => router.push("/procurement/requests")} className="ml-auto flex items-center gap-2 rounded-lg border border-slate-200 px-3 py-2 text-sm"><ClipboardList size={18} />Yêu cầu mua</button> : <><button className="ml-auto flex items-center gap-2 rounded-xl border border-slate-200 px-3 py-2 text-sm font-semibold text-slate-700"><ClipboardList size={18} className="text-brand-600" /><span className="hidden sm:inline">Công việc của tôi</span><span className="grid h-5 min-w-5 place-items-center rounded-full bg-brand-700 px-1 text-xs text-white">6</span></button><button className="grid h-9 w-9 place-items-center rounded-full bg-brand-100 text-xs font-bold text-brand-700">NB</button><ChevronDown size={16} className="text-slate-400" /></>}
      </header>
      <div key={activeEntity ?? "unselected"}>{children}</div>
    </div>
  </main>;
}
