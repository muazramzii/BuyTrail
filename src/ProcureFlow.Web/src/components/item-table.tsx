import type { ReactNode } from 'react'
import { formatMoney, formatPercent, formatQuantity } from '@/lib/format'
import { DataTable, type Column } from './data-table'

interface Line { lineNo: number; description: string; specification?: string | null; quantity: number; unitCode: string; unitPrice: number; taxRate: number; netAmount: number }

/** Priced document lines, the same on every document. */
export function ItemTable<T extends Line>({ caption, lines, extra = [] }: { caption: string; lines: T[]; extra?: Column<T>[] }) {
  return (
    <DataTable<T> caption={caption} rows={lines} rowKey={(l) => String(l.lineNo)} columns={[
      { header: 'Item', lead: true, cell: (l) => <ItemName {...l} /> },
      { header: 'Quantity', align: 'right', cell: (l) => `${formatQuantity(l.quantity)} ${l.unitCode}` },
      ...extra,
      { header: 'Unit price', align: 'right', cell: (l) => formatMoney(l.unitPrice) },
      { header: 'Tax', align: 'right', cell: (l) => formatPercent(l.taxRate) },
      { header: 'Net amount', align: 'right', cell: (l) => formatMoney(l.netAmount) },
    ]} />
  )
}

export function ItemName({ lineNo, description, specification }: { lineNo: number; description: string; specification?: string | null }): ReactNode {
  return (
    <span className="[overflow-wrap:anywhere]">
      <span className="font-medium"><span className="num text-muted">{lineNo}.</span> {description}</span>
      {specification && <span className="block text-[0.8125rem] text-muted">{specification}</span>}
    </span>
  )
}
