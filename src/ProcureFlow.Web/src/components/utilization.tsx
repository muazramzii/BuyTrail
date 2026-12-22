import { formatMoney, formatPercent } from '@/lib/format'

interface Figures { allocated: number; reserved: number; committed: number; spent: number; available: number }

const parts = [
  { key: 'spent', label: 'Spent', color: 'bg-spent' },
  { key: 'committed', label: 'Committed', color: 'bg-committed' },
  { key: 'reserved', label: 'Reserved', color: 'bg-reserved' },
] as const

export function UtilizationLegend() {
  return (
    <ul className="flex flex-wrap gap-x-4 gap-y-1 text-[0.8125rem] text-quiet">
      {parts.map((p) => <li key={p.key} className="flex items-center gap-1.5"><span aria-hidden className={`size-2.5 rounded-sm ${p.color}`} />{p.label}</li>)}
      <li className="flex items-center gap-1.5"><span aria-hidden className="size-2.5 rounded-sm border border-field bg-quiet-tint" />Available</li>
    </ul>
  )
}

/** One budget as a single bar, darkest where the money has already left. */
export function UtilizationBar({ label, ...figures }: Figures & { label: string }) {
  const { allocated } = figures
  const share = (value: number) => (allocated > 0 ? (value / allocated) * 100 : 0)
  const used = share(figures.spent + figures.committed + figures.reserved)
  const summary = `${label}: ${formatPercent(used)} of ${formatMoney(allocated)} used. ${parts.map((p) => `${p.label} ${formatMoney(figures[p.key])}`).join(', ')}, available ${formatMoney(figures.available)}.`
  return (
    <div role="img" aria-label={summary} tabIndex={0} className="group relative rounded-sm">
      <div className="flex h-3 gap-0.5 overflow-hidden rounded-sm bg-quiet-tint">
        {parts.map((p) => figures[p.key] > 0 && <span key={p.key} className={`${p.color} min-w-0.5 last:rounded-r-sm`} style={{ width: `${share(figures[p.key])}%` }} />)}
      </div>
      <div aria-hidden className="num pointer-events-none absolute top-full left-0 z-10 mt-1.5 hidden w-60 rounded-control bg-navy px-3 py-2 text-[0.8125rem] text-white group-hover:block group-focus-visible:block">
        {parts.map((p) => <p key={p.key} className="flex justify-between gap-4"><span>{p.label}</span><span>{formatMoney(figures[p.key])}</span></p>)}
        <p className="mt-1 flex justify-between gap-4 border-t border-navy-label pt-1"><span>Available</span><span>{formatMoney(figures.available)}</span></p>
      </div>
    </div>
  )
}
