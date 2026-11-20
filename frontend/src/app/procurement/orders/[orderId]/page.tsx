import { OrderDetail } from "@/features/procurement/components/order-detail";
import { purchaseOrders } from "@/features/procurement/data/orders";

export function generateStaticParams() {
  return purchaseOrders.map((order) => ({ orderId: order.id }));
}

export default async function OrderDetailPage({ params }: PageProps<"/procurement/orders/[orderId]">) {
  const { orderId } = await params;
  return <OrderDetail orderId={orderId} />;
}
