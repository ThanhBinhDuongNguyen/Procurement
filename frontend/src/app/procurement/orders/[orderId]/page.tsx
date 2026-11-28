import { OrderDetail } from "@/features/procurement/components/order-detail";
import { purchaseOrders } from "@/features/procurement/data/orders";
import { ProcurementShell } from "@/features/procurement/components/procurement-shell";
import { ApiResourceDetail } from "@/features/procurement/components/api-resource-detail";

export function generateStaticParams() {
  return purchaseOrders.map((order) => ({ orderId: order.id }));
}

export default async function OrderDetailPage({ params }: PageProps<"/procurement/orders/[orderId]">) {
  const { orderId } = await params;
  return process.env.NEXT_PUBLIC_PROCUREMENT_MODE === "api" ? <ProcurementShell><ApiResourceDetail key={orderId} kind="orders" id={orderId} /></ProcurementShell> : <OrderDetail orderId={orderId} />;
}
