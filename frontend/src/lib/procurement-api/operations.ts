import { procurementFetch } from "./client";

export const previewImport = (body: unknown) => procurementFetch<{ checksum: string; accepted: number; rejected: number }>("/imports/preview", { method: "POST", body: JSON.stringify(body) });
export const commitImport = (id: string, expectedVersion: number, checksum: string) => procurementFetch<{ id: string; status: string; version: number }>(`/imports/${encodeURIComponent(id)}/commit`, { method: "POST", body: JSON.stringify({ expectedVersion, checksum }) });
export const transitionException = (id: string, action: "wait-external" | "request-closure" | "approve-closure", body: unknown) => procurementFetch(`/exceptions/${id}/${action}`, { method: "POST", body: JSON.stringify(body) });
export const updateSourceAuthority = (body: unknown) => procurementFetch("/sources/authority", { method: "POST", body: JSON.stringify(body) });
