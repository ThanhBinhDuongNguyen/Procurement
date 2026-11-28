import { ReceiptDetail } from "@/features/procurement/components/receipt-detail";
import { receipts } from "@/features/procurement/data/receipts";
import { ProcurementShell } from "@/features/procurement/components/procurement-shell";
import { ApiResourceDetail } from "@/features/procurement/components/api-resource-detail";

export function generateStaticParams() { return receipts.map((receipt) => ({ receiptId: receipt.id })); }

export default async function ReceiptDetailPage({ params }: PageProps<"/procurement/receipts/[receiptId]">) {
  const { receiptId } = await params;
  return process.env.NEXT_PUBLIC_PROCUREMENT_MODE === "api" ? <ProcurementShell><ApiResourceDetail key={receiptId} kind="receipts" id={receiptId} /></ProcurementShell> : <ReceiptDetail receiptId={receiptId} />;
}
