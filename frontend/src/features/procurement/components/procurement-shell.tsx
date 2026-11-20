"use client";

import { usePathname, useRouter } from "next/navigation";
import { useState, type ReactNode } from "react";
import { ChevronDown, ClipboardList, Menu, Search } from "lucide-react";
import { ProcurementSidebar } from "./procurement-dashboard";

export function ProcurementShell({ children }: { children: ReactNode }) {
  const pathname = usePathname();
  const router = useRouter();
  const isOperationsRoute = ["/imports", "/exceptions", "/configuration", "/reports"].some((route) => pathname.includes(route));
  const [expanded, setExpanded] = useState(true);
  const [mobileOpen, setMobileOpen] = useState(false);
  const [role, setRole] = useState("Buyer");
  const [purchaseOpen, setPurchaseOpen] = useState(true);
  const [payOpen, setPayOpen] = useState(() => isOperationsRoute);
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

  return <main className="min-h-screen bg-[#f7f7fb] text-slate-800">
    {mobileOpen && <button aria-label="Đóng lớp phủ điều hướng" className="fixed inset-0 z-20 bg-slate-950/30 lg:hidden" onClick={() => setMobileOpen(false)} />}
    <ProcurementSidebar activeMenu={activeMenu} expanded={expanded} mobileOpen={mobileOpen} purchaseOpen={purchaseOpen} payOpen={payOpen}
      onToggle={() => setExpanded((value) => !value)} onMobileClose={() => setMobileOpen(false)} onOrdersClick={() => { setMobileOpen(false); router.push("/procurement/orders"); }} onReceiptsClick={() => { setMobileOpen(false); router.push("/procurement/receipts"); }} onNavigate={(path) => { setMobileOpen(false); router.push(path); }}
      onPurchaseToggle={() => setPurchaseOpen((value) => !value)} onPayToggle={() => setPayOpen((value) => !value)} />
    <div className={`transition-[padding] duration-200 ${expanded ? "lg:pl-[250px]" : "lg:pl-[76px]"}`}>
      <header className="sticky top-0 z-20 flex h-[76px] items-center gap-4 border-b border-slate-200 bg-white px-5 sm:px-8">
        <button aria-label="Mở điều hướng" className="grid h-10 w-10 place-items-center rounded-lg border border-slate-200 text-slate-600 lg:hidden" onClick={() => setMobileOpen(true)}><Menu size={19} /></button>
        <label className="hidden max-w-[470px] flex-1 items-center gap-2 rounded-xl bg-slate-50 px-4 py-2.5 text-sm text-slate-400 md:flex"><Search size={17} /><input className="w-full bg-transparent outline-none" placeholder="Tìm PO, PR, nhà cung cấp..." /></label>
        <select aria-label="Vai trò demo" value={role} onChange={(event) => setRole(event.target.value)} className="hidden h-10 rounded-xl border border-violet-200 bg-violet-50 px-2 text-xs font-bold text-violet-700 sm:block"><option>Requester</option><option>Buyer</option><option>Approver</option><option>Warehouse / QC</option><option>AP</option><option>Admin</option></select>
        <button className="ml-auto flex items-center gap-2 rounded-xl border border-slate-200 px-3 py-2 text-sm font-semibold text-slate-700"><ClipboardList size={18} className="text-violet-600" /><span className="hidden sm:inline">Công việc của tôi</span><span className="grid h-5 min-w-5 place-items-center rounded-full bg-fuchsia-500 px-1 text-[11px] text-white">6</span></button>
        <button className="grid h-9 w-9 place-items-center rounded-full bg-violet-100 text-xs font-bold text-violet-700">NB</button><ChevronDown size={16} className="text-slate-400" />
      </header>
      {children}
    </div>
  </main>;
}
