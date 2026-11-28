import { ReceiptsList } from "@/features/procurement/components/receipts-list";
import { ApiReceipts } from "@/features/procurement/components/api-receipts";
import { ProcurementShell } from "@/features/procurement/components/procurement-shell";

export default function ReceiptsPage() { return process.env.NEXT_PUBLIC_PROCUREMENT_MODE === "api" ? <ProcurementShell><ApiReceipts /></ProcurementShell> : <ReceiptsList />; }
