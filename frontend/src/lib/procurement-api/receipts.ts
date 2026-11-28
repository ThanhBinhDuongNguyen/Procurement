import { procurementFetch } from "./client";

export const confirmReceiptQc = (body: unknown) => procurementFetch<{ id?: string; status?: string; replay?: boolean }>("/receipts/qc-confirm", { method: "POST", body: JSON.stringify(body) });
