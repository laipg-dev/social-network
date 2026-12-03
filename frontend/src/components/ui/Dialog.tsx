import { useEffect, useRef, type PropsWithChildren } from 'react'
import { X } from 'lucide-react'
import { Button } from './Button'
export function Dialog({ open, onClose, title, children }: PropsWithChildren<{ open: boolean; onClose: () => void; title: string }>) {
  const ref = useRef<HTMLDialogElement>(null)
  useEffect(() => { const el = ref.current; if (!el) return; if (open && !el.open) el.showModal(); if (!open && el.open) el.close() }, [open])
  return <dialog ref={ref} onClose={onClose} aria-label={title} className="w-[min(92vw,32rem)] rounded-2xl border border-border p-0 shadow-xl backdrop:bg-slate-950/30">
    <div className="flex items-center justify-between border-b border-border px-5 py-4"><h2 className="font-semibold">{title}</h2><Button variant="ghost" size="icon" onClick={() => ref.current?.close()} aria-label="Close dialog"><X size={18} /></Button></div>
    <div className="p-5">{children}</div>
  </dialog>
}
