import { procurementDownload, procurementFetch } from "./client";

export type ImportPreview = { id: string; legalEntityId: string; checksum: string; status: string; version: number; total: number; accepted: number; duplicate: number; rejected: number; pending: number; correctionOfBatchId: string | null; correctionReason: string | null; correctedByBatchId: string | null };
export type ImportCorrection = { correctionOfBatchId?: string; correctionExpectedVersion?: number; correctionReason?: string };
export type ImportEvidenceRow = { id: string; rowNumber: number; externalId: string; kind: string; status: string; errorCode: string | null; raw: string };
export const previewReceiptCsv = (legalEntityId: string, csv: string, key: string, correction: ImportCorrection = {}) => procurementFetch<ImportPreview>("/imports/receipt-csv/preview", { method: "POST", headers: { "Idempotency-Key": key }, body: JSON.stringify({ legalEntityId, csv, ...correction }) });
export const previewMasterCsv = (kind: "sku" | "po", body: { legalEntityId: string; csv: string; quantityStep?: string; paymentTerms?: string; approvedRequestLines?: Record<string, string> } & ImportCorrection, key: string) => procurementFetch<ImportPreview>(`/imports/${kind}-csv/preview`, { method: "POST", headers: { "Idempotency-Key": key }, body: JSON.stringify(body) });
export const commitReceiptImport = (preview: ImportPreview, key: string) => procurementFetch<ImportPreview>(`/imports/${preview.id}/commit`, { method: "POST", headers: { "Idempotency-Key": key }, body: JSON.stringify({ expectedVersion: preview.version, checksum: preview.checksum }) });
export const getImportRows = (id: string) => procurementFetch<ImportEvidenceRow[]>(`/imports/${id}/rows`);
export const downloadImportErrors = (id: string) => procurementDownload(`/imports/${id}/error-file`);
export const getImportBatch = (id: string) => procurementFetch<ImportPreview>(`/imports/${encodeURIComponent(id)}`);
export const revalidateImport = (preview: ImportPreview, evidenceReference: string) => procurementFetch<ImportPreview>(`/imports/${preview.id}/revalidate`, { method: "POST", body: JSON.stringify({ expectedVersion: preview.version, evidenceReference }) });
