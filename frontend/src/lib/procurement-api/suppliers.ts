import { procurementFetch } from "./client";

export type SupplierApiDto = { id: string; code: string; name: string; status: "Draft" | "Verified" | "Blocked"; version: number };
export const listSuppliers = (legalEntityId: string) => procurementFetch<SupplierApiDto[]>(`/suppliers?legalEntityId=${encodeURIComponent(legalEntityId)}`);
export const verifySupplier = (id: string, expectedVersion: number) => procurementFetch<SupplierApiDto>(`/suppliers/${id}/verify`, { method: "POST", body: JSON.stringify({ expectedVersion }) });
export const createSupplier = (body: { legalEntityId: string; code: string; name: string; countryCode: string; taxIdentity: string }) => procurementFetch<SupplierApiDto>("/suppliers", { method: "POST", body: JSON.stringify(body) });
export const blockSupplier = (id: string, expectedVersion: number, reason: string) => procurementFetch<SupplierApiDto>(`/suppliers/${id}/block`, { method: "POST", body: JSON.stringify({ expectedVersion, reason }) });
export type AccountProposal = { id: string; supplierVersion: number; proposedBy: string; evidenceReference: string; approvedBy: string | null; verificationReference: string | null; version: number };
export const getAccountProposals = (id: string) => procurementFetch<AccountProposal[]>(`/suppliers/${id}/payment-account-proposals`);
export const proposeAccount = (id: string, expectedVersion: number, accountReference: string, evidenceReference: string) => procurementFetch(`/suppliers/${id}/payment-account-proposals`, { method: "POST", body: JSON.stringify({ expectedVersion, accountReference, evidenceReference }) });
export const approveAccount = (id: string, expectedVersion: number, verificationReference: string) => procurementFetch(`/suppliers/payment-account-proposals/${id}/approve`, { method: "POST", body: JSON.stringify({ expectedVersion, verificationReference }) });
