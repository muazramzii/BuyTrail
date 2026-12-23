import { useEffect, useRef, useState, type ReactNode } from 'react'

/** A button that opens a small panel. Closes on Escape, on an outside click and when focus leaves. */
export function Popover({ button, label, className, children }: { button: ReactNode; label: string; className?: string; children: (close: () => void) => ReactNode }) {
  const [open, setOpen] = useState(false)
  const root = useRef<HTMLDivElement>(null)
  const trigger = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (!open) return
    const outside = (event: Event) => {
      if (!root.current?.contains(event.target as Node)) setOpen(false)
    }
    const escape = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return
      setOpen(false)
      trigger.current?.focus()
    }
    document.addEventListener('pointerdown', outside)
    document.addEventListener('focusin', outside)
    document.addEventListener('keydown', escape)
    return () => {
      document.removeEventListener('pointerdown', outside)
      document.removeEventListener('focusin', outside)
      document.removeEventListener('keydown', escape)
    }
  }, [open])

  return (
    <div ref={root} className="relative">
      <button ref={trigger} type="button" aria-expanded={open} onClick={() => setOpen(!open)}
        className="inline-flex min-h-11 items-center gap-2 rounded-control px-2.5 text-quiet transition-colors hover:bg-quiet-tint hover:text-ink active:bg-line">
        <span className="sr-only">{label}</span>
        <span aria-hidden className="contents">{button}</span>
      </button>
      {open && (
        <div className={`panel absolute right-0 z-30 mt-1 max-w-[calc(100vw-1.5rem)] shadow-lg ${className ?? 'w-64'}`}>
          {children(() => setOpen(false))}
        </div>
      )}
    </div>
  )
}
