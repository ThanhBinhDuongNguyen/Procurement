import { procurementFetch } from "./client";

export type OrderRow = { id: string; code: string; status: string; version: number; warehouseId: string; currency: string; supplierId: string; paymentTerms: string; allowsAdvance: boolean };
export type OrderDetail = OrderRow & { legalEntityId: string; lines: { id: string; purchaseRequestLineId: string | null; skuId: string; uom: string; orderedQuantity: string; cancelledQuantity: string; acceptedQuantity: string; returnedAcceptedQuantity: string; netAcceptedQuantity: string; rejectedQuantity: string; openQuantity: string; unitPriceMinor: string }[] };
export const listOrders = (entity: string, page = 1, search = "") => procurementFetch<{ items: OrderRow[]; total: number; page: number }>(`/orders?${new URLSearchParams({ legalEntityId: entity, page: String(page), search })}`);
export const getOrder = (id: string) => procurementFetch<OrderDetail>(`/orders/${id}`);
export const closeOrder = (id: string, expectedVersion: number, reason: string, evidenceReference: string) => procurementFetch(`/orders/${id}/close`, { method: "POST", body: JSON.stringify({ expectedVersion, reason, evidenceReference }) });

export const createOrder = (body: unknown) => procurementFetch<{ id: string; code: string; status: string; version: number }>("/orders", { method: "POST", body: JSON.stringify(body) });
export const issueOrder = (id: string, expectedVersion: number) => procurementFetch<{ id: string; status: string; version: number }>(`/orders/${id}/issue`, { method: "POST", body: JSON.stringify({ expectedVersion }) });
