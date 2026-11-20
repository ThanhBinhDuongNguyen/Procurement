import { RequestDetail } from "@/features/procurement/components/request-detail";
import { procurementRequests } from "@/features/procurement/data/requests";

export function generateStaticParams() { return procurementRequests.map((request) => ({ requestId: request.id })); }

export default async function RequestDetailPage({ params }: PageProps<"/procurement/requests/[requestId]">) {
  const { requestId } = await params;
  return <RequestDetail requestId={requestId} />;
}
