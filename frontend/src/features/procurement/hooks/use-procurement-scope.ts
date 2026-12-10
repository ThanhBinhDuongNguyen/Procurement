"use client";

import { useEffect, useRef, useState } from "react";
import { useDispatch, useSelector } from "react-redux";
import type { RootState } from "@/app/store";
import { activateProcurementScope } from "@/app/procurement-scope-slice";

export function useProcurementScope(load?: () => Promise<void>) {
  const activeEntity = useSelector((state: RootState) => state.procurementScope.legalEntityId);
  const dispatch = useDispatch();
  const [entity, setEntity] = useState(activeEntity ?? "LE-01");
  const loader = useRef(load);
  useEffect(() => { loader.current = load; }, [load]);
  useEffect(() => { if (activeEntity) void loader.current?.(); }, [activeEntity]);

  // The shell remounts its content on a committed scope change, clearing old forms and requests.
  function activateScope() {
    const value = entity.trim();
    if (!value || value === activeEntity) return false;
    dispatch(activateProcurementScope(value));
    return true;
  }

  return { entity, setEntity, activateScope, activeEntity: activeEntity ?? "LE-01" };
}
