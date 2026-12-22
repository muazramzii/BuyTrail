import clsx from 'clsx'
import { CircleAlert, CircleCheck, Info, X } from 'lucide-react'
import { createContext, useCallback, useContext, useLayoutEffect, useMemo, useRef, useState, type ReactNode, type RefObject } from 'react'
import { Link } from 'react-router-dom'

type Kind = 'success' | 'error' | 'info'
interface Toast { id: number; kind: Kind; text: string; link?: string }
interface ToastApi {
  success: (text: string) => void
  error: (text: string) => void
  info: (text: string, link?: string) => void
}

const Context = createContext<ToastApi | null>(null)
const icons = { success: CircleCheck, error: CircleAlert, info: Info }
const colors = { success: 'text-ok', error: 'text-bad', info: 'text-info' }

/** How far to raise the messages so they never cover the buttons that finish a form. */
function useLift(count: number, stack: RefObject<HTMLDivElement | null>) {
  const [lift, setLift] = useState(0)
  useLayoutEffect(() => {
    if (!count) return
    const measure = () => {
      const bar = document.querySelector('[data-action-bar]')?.getBoundingClientRect()
      const covered = bar && bar.top < window.innerHeight && bar.bottom > window.innerHeight - stack.current!.offsetHeight - 24
      setLift(covered ? window.innerHeight - bar.top : 0)
    }
    measure()
    // The page under a message can change, because messages stay on screen after moving to another page.
    const observer = typeof ResizeObserver === 'undefined' ? undefined : new ResizeObserver(measure)
    observer?.observe(document.body)
    window.addEventListener('scroll', measure, { passive: true })
    window.addEventListener('resize', measure)
    return () => {
      observer?.disconnect()
      window.removeEventListener('scroll', measure)
      window.removeEventListener('resize', measure)
    }
  }, [count, stack])
  return lift
}

export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([])
  const next = useRef(1)
  const stack = useRef<HTMLDivElement>(null)
  const lift = useLift(toasts.length, stack)
  const close = useCallback((id: number) => setToasts((all) => all.filter((t) => t.id !== id)), [])
  const show = useCallback((kind: Kind, text: string, link?: string) => {
    const id = next.current++
    setToasts((all) => [...all.slice(-2), { id, kind, text, link }])
    setTimeout(() => close(id), kind === 'error' ? 10_000 : 6_000)
  }, [close])
  const value = useMemo<ToastApi>(() => ({
    success: (text) => show('success', text), error: (text) => show('error', text), info: (text, link) => show('info', text, link),
  }), [show])

  return (
    <Context.Provider value={value}>
      {children}
      {/* Only errors may cover an open dialog, because they can come from it. */}
      <div ref={stack} aria-live="polite" style={lift ? { marginBottom: lift } : undefined} className={clsx('pointer-events-none fixed inset-x-3 bottom-3 flex flex-col items-end gap-2 sm:left-auto sm:w-96', toasts.some((t) => t.kind === 'error') ? 'z-[60]' : 'z-[45]')}>
        {toasts.map(({ id, kind, text, link }) => {
          const Icon = icons[kind]
          return (
            <div key={id} role={kind === 'error' ? 'alert' : undefined} className="panel pointer-events-auto flex w-full items-start gap-2.5 p-3 shadow-lg">
              <Icon aria-hidden className={clsx('mt-0.5 size-4 shrink-0', colors[kind])} />
              <p className="min-w-0 flex-1 [overflow-wrap:anywhere]">
                {link ? <Link to={link} className="link" onClick={() => close(id)}>{text}</Link> : text}
              </p>
              <button type="button" aria-label="Dismiss message" onClick={() => close(id)} className="-m-2 rounded-control p-3 text-quiet hover:bg-quiet-tint active:bg-line">
                <X aria-hidden className="size-4" />
              </button>
            </div>
          )
        })}
      </div>
    </Context.Provider>
  )
}

export function useToast() {
  const value = useContext(Context)
  if (!value) throw new Error('useToast needs ToastProvider')
  return value
}
