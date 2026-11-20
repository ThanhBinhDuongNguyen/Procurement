import { ReceiptDetail } from "@/features/procurement/components/receipt-detail";
import { receipts } from "@/features/procurement/data/receipts";

export function generateStaticParams() { return receipts.map((receipt) => ({ receiptId: receipt.id })); }

export default async function ReceiptDetailPage({ params }: PageProps<"/procurement/receipts/[receiptId]">) {
  const { receiptId } = await params;
  return <ReceiptDetail receiptId={receiptId} />;
}
