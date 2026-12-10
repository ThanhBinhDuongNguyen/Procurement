"use client";

import { useEffect, useState } from "react";
import { useDispatch, useSelector } from "react-redux";
import { activateProcurementScope } from "@/app/procurement-scope-slice";
import type { RootState } from "@/app/store";
import { getCurrentActor, login, logout, type CurrentActor } from "@/lib/procurement-api/auth";
import { ProcurementApiError } from "@/lib/procurement-api/client";

export function ApiSession() {
  const dispatch = useDispatch();
  const entity = useSelector((state: RootState) => state.procurementScope.legalEntityId);
  const [actor, setActor] = useState<CurrentActor | null>(null);
  const [expanded, setExpanded] = useState(false);
  const [userId, setUserId] = useState("");
  const [password, setPassword] = useState("");
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState("");
  useEffect(() => {
    let active = true;
    getCurrentActor().then(value => { if (active) setActor(value); }).catch(failure => {
      if (active && !(failure instanceof ProcurementApiError && failure.status === 401)) setError("Không kết nối được API.");
    }).finally(() => { if (active) setBusy(false); });
    return () => { active = false; };
  }, []);
  useEffect(() => {
    if (!actor) return;
    const defaultEntity = actor.legalEntities[0];
    if (defaultEntity && (!entity || !actor.legalEntities.includes(entity))) {
      dispatch(activateProcurementScope(defaultEntity));
    }
  }, [actor, entity, dispatch]);
  async function signIn() {
    setBusy(true); setError("");
    try { setActor(await login(userId, password)); setPassword(""); setExpanded(false); window.location.reload(); }
    catch (failure) { setError(failure instanceof ProcurementApiError && failure.status === 401 ? "Tên đăng nhập hoặc mật khẩu không đúng." : "Không đăng nhập được. Kiểm tra kết nối API."); }
    finally { setBusy(false); }
  }
  async function signOut() {
    setBusy(true); setError("");
    try { await logout(); setActor(null); window.location.reload(); }
    catch { setError("Đăng xuất chưa thành công. Thử lại."); }
    finally { setBusy(false); }
  }
  return <div className="relative">
    <button aria-expanded={expanded} onClick={() => setExpanded(value => !value)} className="h-10 rounded-lg border border-line px-3 text-sm font-semibold">{busy ? "Đang kiểm tra…" : actor?.userId ?? "Đăng nhập API"}</button>
    {expanded && <div className="absolute right-0 top-12 z-40 w-72 rounded-xl border border-line bg-white p-4 shadow-lg">
      {actor ? <><p className="text-sm font-bold">{actor.userId}</p><p className="mt-1 text-xs text-muted">{actor.roles.join(", ")}</p><p className="mt-2 text-xs text-muted">Pháp nhân: {actor.legalEntities.join(", ")}</p><p className="mt-2 text-xs text-muted">Kho: {actor.warehouses.includes("*") ? "Tất cả kho trong pháp nhân được cấp" : actor.warehouses.join(", ") || "Chưa được cấp quyền kho"}</p><button disabled={busy} onClick={() => void signOut()} className="mt-4 h-10 rounded-lg border border-line px-3 text-sm">Đăng xuất</button></>
        : <form onSubmit={event => { event.preventDefault(); void signIn(); }} className="space-y-3"><p className="text-sm font-bold">Tài khoản vận hành</p><label className="block text-sm">Tên đăng nhập<input required autoComplete="username" value={userId} onChange={event => setUserId(event.target.value)} className="mt-1 h-10 w-full rounded-lg border border-line px-3" /></label><label className="block text-sm">Mật khẩu<input required type="password" autoComplete="current-password" value={password} onChange={event => setPassword(event.target.value)} className="mt-1 h-10 w-full rounded-lg border border-line px-3" /></label><button disabled={busy} className="h-10 w-full rounded-lg bg-brand-700 text-sm font-semibold text-white disabled:opacity-50">Đăng nhập</button></form>}
      {error && <p role="alert" className="mt-3 text-sm text-rose-700">{error}</p>}
    </div>}
  </div>;
}
