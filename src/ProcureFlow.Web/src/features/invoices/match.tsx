import type { InvoiceDto, MatchResultDto } from '@/api/types'
import { Badge } from '@/components/status'
import { ItemName } from '@/components/item-table'
import { formatMoney, formatPercent, formatQuantity } from '@/lib/format'

function Result({ results }: { results: MatchResultDto[] }) {
  if (results.length === 0) return <span className="text-muted">Not checked yet</span>
  const failed = results.filter((r) => !r.passed)
  if (failed.length === 0) return <Badge tone="ok">Matches</Badge>
  return (
    <ul className="space-y-1.5 text-left">
      {failed.map((r) => (
        <li key={r.check}><Badge tone={r.canBeAccepted ? 'wait' : 'bad'}>{r.canBeAccepted ? 'Differs' : 'Blocked'}</Badge><span className="mt-0.5 block text-[0.8125rem]">{r.message}</span></li>
      ))}
    </ul>
  )
}

/** Order, accepted goods and invoice side by side, one row per item. */
export function ThreeWayMatch({ invoice }: { invoice: InvoiceDto }) {
  const of = (lineNo: number | null, check?: MatchResultDto['check']) => invoice.matchResults.filter((r) => r.lineNo === lineNo && (!check || r.check === check))
  const total = (label: string, order: string, bill: string, check: MatchResultDto['check']) => (
    <tr role="row">
      <td role="cell" data-label="Item" className="lead font-medium">{label}</td>
      <td role="cell" data-label="Purchase order" className="num"><div>{order}</div></td>
      <td role="cell" data-label="Accepted goods" className="none text-muted">Not applicable</td>
      <td role="cell" data-label="This invoice" className="num"><div>{bill}</div></td>
      <td role="cell" data-label="Result"><div><Result results={of(null, check)} /></div></td>
    </tr>
  )
  return (
    <div className="md:overflow-x-auto">
      <table role="table" className="grid-table stacks">
        <caption className="sr-only">Three-way match</caption>
        <thead role="rowgroup"><tr role="row">{['Item', 'Purchase order', 'Accepted goods', 'This invoice', 'Result'].map((h) => <th key={h} role="columnheader" scope="col">{h}</th>)}</tr></thead>
        <tbody role="rowgroup">
          {invoice.lines.map((l) => (
            <tr key={l.lineNo} role="row">
              <td role="cell" data-label="Item" className="lead"><ItemName lineNo={l.lineNo} description={l.description} /></td>
              <td role="cell" data-label="Purchase order" className="num"><div>{formatQuantity(l.orderedQuantity)} {l.unitCode}<span className="block text-[0.8125rem] text-muted">{formatMoney(l.orderedUnitPrice)} each, tax {formatPercent(l.orderedTaxRate)}</span></div></td>
              <td role="cell" data-label="Accepted goods" className="num"><div>{formatQuantity(l.acceptedQuantity)} {l.unitCode}<span className="block text-[0.8125rem] text-muted">{l.billedElsewhere > 0 ? `${formatQuantity(l.billedElsewhere)} on other invoices` : 'None billed elsewhere'}</span></div></td>
              <td role="cell" data-label="This invoice" className="num"><div>{formatQuantity(l.quantity)} {l.unitCode}<span className="block text-[0.8125rem] text-muted">{formatMoney(l.unitPrice)} each, tax {formatPercent(l.taxRate)}</span></div></td>
              <td role="cell" data-label="Result"><div><Result results={of(l.lineNo)} /></div></td>
            </tr>
          ))}
          {total('Shipping', formatMoney(invoice.orderShipping), formatMoney(invoice.shippingAmount), 'Shipping')}
          {total('Invoice total', formatMoney(invoice.orderTotal), formatMoney(invoice.total), 'Commitment')}
        </tbody>
      </table>
    </div>
  )
}
