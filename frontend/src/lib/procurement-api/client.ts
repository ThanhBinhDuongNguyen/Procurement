const baseUrl = process.env.NEXT_PUBLIC_PROCUREMENT_API_URL ?? "";

export class ProcurementApiError extends Error {
  constructor(public readonly status: number, public readonly code: string, message: string) { super(message); }
}

export async function procurementFetch<T>(path: string, init: RequestInit = {}): Promise<T> {
  return apiFetch<T>(`/procurement${path}`, init);
}

export async function apiFetch<T>(path: string, init: RequestInit = {}): Promise<T> {
  const response = await apiResponse(path, init);
  return response.status === 204 ? undefined as T : response.json() as Promise<T>;
}

async function apiResponse(path: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers);
  headers.set("Content-Type", "application/json");
  if (!["GET", "HEAD", "OPTIONS"].includes((init.method ?? "GET").toUpperCase())) {
    if (path.startsWith("/procurement") && !headers.has("Idempotency-Key")) headers.set("Idempotency-Key", crypto.randomUUID());
    const csrf = await fetch(`${baseUrl}/api/auth/csrf`, { credentials: "include", cache: "no-store" });
    if (!csrf.ok) throw new ProcurementApiError(csrf.status, "CSRF_UNAVAILABLE", "Không thể lấy CSRF token.");
    const { token } = await csrf.json() as { token: string };
    headers.set("X-CSRF-TOKEN", token);
  }
  const response = await fetch(`${baseUrl}/api${path}`, { ...init, credentials: "include", headers, cache: "no-store" });
  if (!response.ok) {
    const problem = await response.json().catch(() => ({}));
    throw new ProcurementApiError(response.status, problem.code ?? problem.title ?? "API_ERROR", problem.detail ?? "Không thể thực hiện yêu cầu với Procurement API.");
  }
  return response;
}

export async function procurementDownload(path: string): Promise<Blob> {
  return (await apiResponse(`/procurement${path}`)).blob();
}
