import { RequestForm } from "@/features/procurement/components/request-form";
import { ApiRequests } from "@/features/procurement/components/api-requests";
import { ProcurementShell } from "@/features/procurement/components/procurement-shell";

export default function NewRequestPage() {
  return process.env.NEXT_PUBLIC_PROCUREMENT_MODE === "api" ? <ProcurementShell><ApiRequests /></ProcurementShell> : <RequestForm />;
}
