import { procurementFetch } from "./client";

export type ExceptionRow = { id: string; referenceId: string; reasonCode: string; owner: string; status: string; dueAtUtc: string | null; version: number; closureRequestedBy: string | null; verifiedOutcomeReference: string | null };
export type ExceptionDetail = ExceptionRow & { evidence: string | null; activities: { id: string; actor: string; action: string; evidence: string; outcomeReference: string | null }[] };
export const listExceptions = (entity: string) => procurementFetch<ExceptionRow[]>(`/exceptions?legalEntityId=${encodeURIComponent(entity)}`);
export const getException = (id: string) => procurementFetch<ExceptionDetail>(`/exceptions/${id}`);
export const createException = (body: { legalEntityId: string; referenceId: string; reasonCode: string; owner: string; evidence: string; dueAtUtc: string }) => procurementFetch<ExceptionRow>("/exceptions", { method: "POST", body: JSON.stringify(body) });
export const transitionException = (id: string, action: string, expectedVersion: number, evidence: string, outcomeReference: string) => procurementFetch(`/exceptions/${id}/${action}`, { method: "POST", body: JSON.stringify({ expectedVersion, evidence, verifiedOutcome: Boolean(outcomeReference.trim()), outcomeReference }) });
export const assignException = (id: string, expectedVersion: number, owner: string, dueAtUtc: string, evidence: string) => procurementFetch(`/exceptions/${id}/assign`, { method: "POST", body: JSON.stringify({ expectedVersion, owner, dueAtUtc, evidence }) });
