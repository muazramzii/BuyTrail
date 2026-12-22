import clsx from 'clsx'
import { ArrowDown, ArrowUp, ChevronLeft, ChevronRight } from 'lucide-react'
import type { ReactNode } from 'react'
import { useScrollable } from '@/lib/use-scrollable'
import { Button } from './button'

export interface Column<T> {
  header: string
  cell: (row: T) => ReactNode
  align?: 'right'
  /** Sort key understood by the API. */
  sort?: string
  /** The field that heads the row on a phone. */
  lead?: boolean
  /** Holds a button that names itself, so phones do not repeat the heading. */
  action?: boolean
}

interface DataTableProps<T> {
  caption: string
  columns: Column<T>[]
  rows: T[]
  rowKey: (row: T) => string
  sort?: string
  onSort?: (sort: string) => void
}

export function DataTable<T>({ caption, columns, rows, rowKey, sort, onSort }: DataTableProps<T>) {
  const sortable = onSort ? columns.filter((c) => c.sort) : []
  const current = sort?.replace(/^-/, '')
  const descending = sort?.startsWith('-')
  const [box, scrolls] = useScrollable<HTMLDivElement>()
  return (
    <>
      {sortable.length > 0 && (
        <label className="flex items-center gap-2 border-b border-line px-4 py-2 md:hidden">
          <span className="shrink-0 text-[0.8125rem] text-muted">Sort by</span>
          <select className="control" value={sort ?? ''} onChange={(e) => onSort!(e.target.value)}>
            <option value="">Default order</option>
            {sortable.flatMap((c) => [
              <option key={c.sort} value={c.sort}>{c.header}, ascending</option>,
              <option key={`-${c.sort}`} value={`-${c.sort}`}>{c.header}, descending</option>,
            ])}
          </select>
        </label>
      )}
      <div ref={box} className="md:overflow-x-auto" {...(scrolls && { tabIndex: 0, role: 'region', 'aria-label': `${caption}, scrolls sideways` })}>
        <table role="table" className="grid-table stacks">
          <caption className="sr-only">{caption}</caption>
          <thead role="rowgroup">
            <tr role="row">
              {columns.map((c) => (
                <th key={c.header} role="columnheader" scope="col" className={clsx(c.align)} aria-sort={c.sort && c.sort === current ? (descending ? 'descending' : 'ascending') : undefined}>
                  {c.sort && onSort ? (<>
                    <span className="md:hidden">{c.header}</span>
                    <button type="button" onClick={() => onSort(c.sort === current && !descending ? `-${c.sort}` : c.sort!)}
                      className="-mx-1 hidden min-h-6 items-center gap-1 rounded px-1 hover:text-ink active:text-brand md:inline-flex">
                      {c.header}
                      {c.sort === current && (descending ? <ArrowDown aria-hidden className="size-3.5" /> : <ArrowUp aria-hidden className="size-3.5" />)}
                    </button>
                  </>) : c.header}
                </th>
              ))}
            </tr>
          </thead>
          <tbody role="rowgroup">
            {rows.map((row) => (
              <tr key={rowKey(row)} role="row" className="hover:bg-page">
                {columns.map((c) => {
                  const content = c.cell(row)
                  const empty = content === '' || content === null || content === undefined || content === false
                  return <td key={c.header} role="cell" data-label={c.action ? undefined : c.header} className={clsx(c.align, c.lead && 'lead', empty && 'none')}><div>{content}</div></td>
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  )
}

export function Pagination({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (page: number) => void }) {
  const last = Math.max(1, Math.ceil(total / pageSize))
  if (total === 0) return null
  return (
    <nav aria-label="Pages" className="flex flex-wrap items-center justify-between gap-2 border-t border-line px-4 py-2.5">
      <p className="num text-[0.8125rem] text-muted">{(page - 1) * pageSize + 1} to {Math.min(total, page * pageSize)} of {total}</p>
      {last > 1 && (
        <div className="flex items-center gap-2">
          <Button disabled={page <= 1} onClick={() => onPage(page - 1)} icon={<ChevronLeft aria-hidden className="size-4" />}>Previous</Button>
          <Button disabled={page >= last} onClick={() => onPage(page + 1)}>Next<ChevronRight aria-hidden className="size-4" /></Button>
        </div>
      )}
    </nav>
  )
}
