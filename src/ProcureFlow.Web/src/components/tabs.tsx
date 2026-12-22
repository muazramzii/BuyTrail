import clsx from 'clsx'
import { useId, useRef, type KeyboardEvent, type ReactNode } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useCurrentInView } from '@/lib/use-scrollable'

export interface Tab { key: string; label: string; count?: number; content: ReactNode }

const style = (active: boolean) =>
  clsx('-mb-px inline-flex min-h-11 items-center gap-1.5 border-b-2 px-3 font-medium whitespace-nowrap transition-colors md:min-h-10',
    active ? 'border-brand text-brand' : 'border-transparent text-quiet hover:border-field hover:text-ink active:text-brand')

/** Tabs whose choice lives in the address, so a link opens the same tab. */
export function Tabs({ label, tabs }: { label: string; tabs: Tab[] }) {
  const id = useId()
  const [params, setParams] = useSearchParams()
  const buttons = useRef<Array<HTMLButtonElement | null>>([])
  const found = tabs.findIndex((t) => t.key === params.get('tab'))
  const active = Math.max(0, found)
  const strip = useRef<HTMLDivElement>(null)
  useCurrentInView(active, strip)
  const select = (index: number) => setParams((p) => {
    p.set('tab', tabs[index]!.key)
    return p
  }, { replace: true })

  const move = (event: KeyboardEvent) => {
    const target = { ArrowRight: active + 1, ArrowLeft: active - 1, Home: 0, End: tabs.length - 1 }[event.key]
    if (target === undefined) return
    event.preventDefault()
    const index = (target + tabs.length) % tabs.length
    select(index)
    buttons.current[index]?.focus()
  }

  return (
    <>
      <div ref={strip} role="tablist" aria-label={label} onKeyDown={move} className="flex overflow-x-auto border-b border-line px-1">
        {tabs.map((tab, i) => (
          <button key={tab.key} ref={(el) => { buttons.current[i] = el }} type="button" role="tab" id={`${id}-${tab.key}`} aria-selected={i === active}
            aria-controls={`${id}-panel`} tabIndex={i === active ? 0 : -1} onClick={() => select(i)} className={style(i === active)}>
            {tab.label}
            {tab.count !== undefined && <span className="num text-[0.8125rem] font-normal text-muted">{tab.count}</span>}
          </button>
        ))}
      </div>
      <div role="tabpanel" id={`${id}-panel`} aria-labelledby={`${id}-${tabs[active]!.key}`}>{tabs[active]!.content}</div>
    </>
  )
}

/** Filters that look like tabs. They change the list, not the panel, so they are plain toggle buttons. */
export function FilterTabs({ label, options, value, onChange }: { label: string; options: Array<{ value: string; label: string }>; value: string; onChange: (value: string) => void }) {
  const strip = useRef<HTMLDivElement>(null)
  useCurrentInView(value, strip)
  return (
    <div ref={strip} role="group" aria-label={label} className="flex overflow-x-auto border-b border-line px-1">
      {options.map((o) => (
        <button key={o.label} type="button" aria-pressed={o.value === value} onClick={() => onChange(o.value)} className={style(o.value === value)}>{o.label}</button>
      ))}
    </div>
  )
}
