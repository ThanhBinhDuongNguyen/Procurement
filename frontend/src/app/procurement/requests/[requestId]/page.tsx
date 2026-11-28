import { RequestDetail } from "@/features/procurement/components/request-detail";
import { procurementRequests } from "@/features/procurement/data/requests";
import { ProcurementShell } from "@/features/procurement/components/procurement-shell";
import { ApiResourceDetail } from "@/features/procurement/components/api-resource-detail";

export function generateStaticParams() { return procurementRequests.map((request) => ({ requestId: request.id })); }

export default async function RequestDetailPage({ params }: PageProps<"/procurement/requests/[requestId]">) {
  const { requestId } = await params;
  return process.env.NEXT_PUBLIC_PROCUREMENT_MODE === "api" ? <ProcurementShell><ApiResourceDetail key={requestId} kind="requests" id={requestId} /></ProcurementShell> : <RequestDetail requestId={requestId} />;
}
