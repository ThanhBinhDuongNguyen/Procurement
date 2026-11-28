import { OrdersList } from "@/features/procurement/components/orders-list";
import { ApiOrders } from "@/features/procurement/components/api-orders";
import { ProcurementShell } from "@/features/procurement/components/procurement-shell";

export default function OrdersPage() {
  return process.env.NEXT_PUBLIC_PROCUREMENT_MODE === "api" ? <ProcurementShell><ApiOrders /></ProcurementShell> : <OrdersList />;
}
