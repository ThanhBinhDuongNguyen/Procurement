import { procurementFetch } from "./client";

export type ReportSummary = {
  legalEntityId: string; warehouseId: string | null; currency: string;
  snapshotAt: string; timezone: string; definitionVersion: string;
  totalOrders: number; openOrders: number; openExceptions: number;
  orderedMinor: string; openObligationMinor: string; source: string; unknownCount: number;
};
export const getReportSummary = (legalEntityId: string, currency: string, warehouseId?: string) => {
  const query = new URLSearchParams({ legalEntityId, currency });
  if (warehouseId) query.set("warehouseId", warehouseId);
  return procurementFetch<ReportSummary>(`/reports/summary?${query}`);
};
