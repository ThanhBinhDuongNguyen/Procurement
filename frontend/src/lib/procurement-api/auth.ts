import { apiFetch } from "./client";

export type CurrentActor = { userId: string; roles: string[]; legalEntities: string[]; warehouses: string[] };
export const getCurrentActor = () => apiFetch<CurrentActor>("/auth/me");
export const login = (userId: string, password: string) => apiFetch<CurrentActor>("/auth/development-login", { method: "POST", body: JSON.stringify({ userId, password }) });
export const logout = () => apiFetch<void>("/auth/logout", { method: "POST", body: "{}" });
