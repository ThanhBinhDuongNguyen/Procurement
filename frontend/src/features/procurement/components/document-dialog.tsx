"use client";

import { useEffect, useId, useRef, type ReactNode, type RefObject } from "react";
import { X } from "lucide-react";
import { trapDialogFocus } from "@/lib/dialog-focus";

export function DocumentDialog({ open, title, subtitle, busy, returnFocusRef, onClose, children }: {
  open: boolean;
  title: string;
  subtitle: string;
  busy: boolean;
  returnFocusRef: RefObject<HTMLButtonElement | null>;
  onClose: () => void;
  children: ReactNode;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  useEffect(() => {
    if (!open) return;
    const modal = dialog.current;
    if (!modal) return;
    const trigger = returnFocusRef.current;
    const previousOverflow = document.body.style.overflow;
    modal.showModal();
    document.body.style.overflow = "hidden";
    return () => {
      modal.close();
      document.body.style.overflow = previousOverflow;
      if (trigger?.isConnected) trigger.focus();
    };
  }, [open, returnFocusRef]);

  return <dialog ref={dialog} aria-labelledby={titleId} onKeyDown={trapDialogFocus}
    onCancel={event => { event.preventDefault(); if (!busy) onClose(); }}
    onClick={event => { if (event.target === event.currentTarget && !busy) onClose(); }}
    className="m-auto max-h-[calc(100dvh-2rem)] w-[calc(100%-2rem)] max-w-4xl overflow-hidden rounded-2xl border border-line bg-white p-0 text-inherit shadow-2xl backdrop:bg-slate-950/50 open:flex open:flex-col">
    {open && <>
      <div className="flex shrink-0 items-start justify-between gap-4 border-b border-line px-5 py-4 sm:px-6">
        <div><h2 id={titleId} className="text-lg font-bold">{title}</h2><p className="mt-1 text-sm text-muted">{subtitle}</p></div>
        <button type="button" disabled={busy} onClick={onClose} aria-label="Đóng chi tiết" className="flex size-10 shrink-0 items-center justify-center rounded-lg border border-line hover:bg-slate-50 disabled:opacity-50"><X size={20} aria-hidden="true" /></button>
      </div>
      <div className="min-h-0 overflow-y-auto overscroll-contain px-5 pb-6 sm:px-6">{children}</div>
      <div className="flex shrink-0 justify-end border-t border-line px-5 py-4 sm:px-6"><button type="button" disabled={busy} onClick={onClose} className="h-10 rounded-lg border border-line bg-white px-3 text-sm disabled:opacity-50">Đóng</button></div>
    </>}
  </dialog>;
}
