import clsx from 'clsx'
import { useEffect, type ReactNode } from 'react'

export function useTitle(title: string) {
  useEffect(() => {
    document.title = `${title} | ProcureFlow`
  }, [title])
}

interface PageHeaderProps {
  title: string
  /** Document number, shown above the title because people quote it. */
  reference?: string
  status?: ReactNode
  children?: ReactNode
  actions?: ReactNode
}

export function PageHeader({ title, reference, status, children, actions }: PageHeaderProps) {
  useTitle(reference ? `${reference} ${title}` : title)
  return (
    <header className="mb-5 flex flex-wrap items-start justify-between gap-x-6 gap-y-3">
      <div className="min-w-0 max-w-3xl">
        {(reference || status) && (
          <div className="mb-1 flex flex-wrap items-center gap-x-3 gap-y-1">
            {reference && <span className="num font-medium text-quiet">{reference}</span>}
            {status}
          </div>
        )}
        <h1 className="text-xl font-semibold tracking-tight text-balance [overflow-wrap:anywhere] md:text-2xl">{title}</h1>
        {children && <div className="mt-1 text-quiet">{children}</div>}
      </div>
      {actions && <div className="no-print flex flex-wrap items-center gap-2">{actions}</div>}
    </header>
  )
}

export function Panel({ title, note, actions, className, flush, children }: { title?: string; note?: ReactNode; actions?: ReactNode; className?: string; flush?: boolean; children: ReactNode }) {
  return (
    <section className={clsx('panel min-w-0', className)}>
      {title && (
        <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 border-b border-line px-4 py-3">
          <div className="min-w-0">
            <h2 className="font-semibold">{title}</h2>
            {note && <div className="text-[0.8125rem] text-muted">{note}</div>}
          </div>
          {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
        </div>
      )}
      <div className={clsx(!flush && 'p-4')}>{children}</div>
    </section>
  )
}

export function Facts({ items, columns = 2 }: { items: Array<[string, ReactNode] | false | null | undefined>; columns?: 1 | 2 | 3 }) {
  return (
    <dl className={clsx('grid gap-x-6 gap-y-3', columns === 2 && 'sm:grid-cols-2', columns === 3 && 'sm:grid-cols-2 lg:grid-cols-3')}>
      {items.filter((item) => !!item).map(([label, value]) => (
        <div key={label} className="min-w-0">
          <dt className="text-[0.8125rem] text-muted">{label}</dt>
          <dd className="[overflow-wrap:anywhere] whitespace-pre-line">{value}</dd>
        </div>
      ))}
    </dl>
  )
}

/** The figures block at the foot of every document, right aligned like a printed one. */
export function Totals({ rows, total, totalLabel = 'Total' }: { rows: Array<[string, string] | false | null | undefined>; total: string; totalLabel?: string }) {
  return (
    <dl className="num ml-auto w-full max-w-72 space-y-1">
      {rows.filter((r) => !!r).map(([label, value]) => (
        <div key={label} className="flex justify-between gap-6"><dt className="text-muted">{label}</dt><dd>{value}</dd></div>
      ))}
      <div className="flex justify-between gap-6 border-t border-ink pt-1.5 font-semibold"><dt>{totalLabel}</dt><dd>{total}</dd></div>
    </dl>
  )
}

export function Notice({ tone, title, children, actions }: { tone: 'bad' | 'wait' | 'info' | 'ok'; title: string; children?: ReactNode; actions?: ReactNode }) {
  const tones = { bad: 'bg-bad-tint text-bad', wait: 'bg-wait-tint text-wait', info: 'bg-info-tint text-info', ok: 'bg-ok-tint text-ok' }
  return (
    <div className={clsx('mb-4 flex flex-wrap items-start justify-between gap-3 rounded-panel px-4 py-3', tones[tone])}>
      <div className="min-w-0 max-w-prose">
        <p className="font-semibold">{title}</p>
        {children && <div className="text-ink [overflow-wrap:anywhere]">{children}</div>}
      </div>
      {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
    </div>
  )
}
