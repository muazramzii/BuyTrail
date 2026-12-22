import { Link, useParams } from 'react-router-dom'
import { useGet, useList } from '@/api/hooks'
import type { BudgetDetail, BudgetLedgerDto, PagedResultOfBudgetLedgerDto } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { DataTable, Pagination } from '@/components/data-table'
import { DateFilter, FilterBar } from '@/components/filters'
import { Notice, PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { UtilizationBar, UtilizationLegend } from '@/components/utilization'
import { formatDateTime, formatMoney, humanize } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

const routes: Record<string, [string, string]> = {
  Requisition: ['/requisitions', 'requisitions.view'], PurchaseOrder: ['/purchase-orders', 'orders.view'], Invoice: ['/invoices', 'invoices.view'], Payment: ['/invoices', 'invoices.view'],
}
const signed = (value: number) => (value === 0 ? '' : `${value > 0 ? '+' : '-'}${formatMoney(Math.abs(value))}`)

export default function BudgetLedger() {
  const { id } = useParams()
  const { can } = useAuth()
  const list = useListParams(['from', 'to'])
  const budget = useGet<BudgetDetail>(`/budgets/${id}`)
  const ledger = useList<PagedResultOfBudgetLedgerDto>(`/budgets/${id}/ledger`, list.query)

  const document = (entry: BudgetLedgerDto) => {
    const route = routes[entry.documentType]
    return route && can(route[1]) && entry.documentType !== 'Payment' ? <Link className="link num" to={`${route[0]}/${entry.documentId}`}>{entry.documentReference}</Link> : <span className="num">{entry.documentReference}</span>
  }

  return (
    <QueryView query={budget} what="budget" rows={8}>
      {({ budget: b, ledger: check }) => (
        <>
          <PageHeader title={`${b.departmentName}, ${b.categoryName}`} reference={`FY${b.fiscalYear}`}>Every change to this budget, newest first.</PageHeader>
          {!check.isBalanced && <Notice tone="bad" title="The ledger does not add up to the balance">Ledger totals: allocated {formatMoney(check.allocated)}, reserved {formatMoney(check.reserved)}, committed {formatMoney(check.committed)}, spent {formatMoney(check.spent)}. Ask an administrator to investigate before approving more spending.</Notice>}
          <Panel className="mb-5">
            <dl className="num mb-3 grid grid-cols-2 gap-x-6 gap-y-3 sm:grid-cols-5">
              {([['Allocated', b.allocated], ['Spent', b.spent], ['Committed', b.committed], ['Reserved', b.reserved], ['Available', b.available]] as const).map(([label, value]) => (
                <div key={label}><dt className="text-[0.8125rem] text-muted">{label}</dt><dd className="text-base font-semibold">{formatMoney(value)}</dd></div>
              ))}
            </dl>
            <UtilizationBar label={`${b.departmentName}, ${b.categoryName}`} {...b} />
            <div className="mt-2 flex flex-wrap justify-between gap-2"><UtilizationLegend />{check.isBalanced && <p className="text-[0.8125rem] text-ok">Ledger and balance agree.</p>}</div>
          </Panel>
          <Panel title="Ledger" flush>
            <FilterBar list={list}><DateFilter list={list} /></FilterBar>
            <QueryView query={ledger} what="ledger" rows={8}>
              {(data) => data.items.length === 0 ? <Empty title="No entries in this period" /> : (
                <>
                  <DataTable caption="Budget ledger" rows={data.items} rowKey={(e) => String(e.sequence)} columns={[
                    { header: 'Entry', lead: true, cell: (e) => <><span className="font-medium">{humanize(e.type)}</span><span className="block text-[0.8125rem] text-muted">{formatDateTime(e.occurredAt)}, {e.actor}</span>{e.note && <span className="block text-quiet">{e.note}</span>}</> },
                    { header: 'Document', cell: document },
                    { header: 'Allocated', align: 'right', cell: (e) => signed(e.allocatedDelta) },
                    { header: 'Reserved', align: 'right', cell: (e) => signed(e.reservedDelta) },
                    { header: 'Committed', align: 'right', cell: (e) => signed(e.committedDelta) },
                    { header: 'Spent', align: 'right', cell: (e) => signed(e.spentDelta) },
                    { header: 'Available after', align: 'right', cell: (e) => <span className="font-semibold">{formatMoney(e.availableAfter)}</span> },
                  ]} />
                  <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
                </>
              )}
            </QueryView>
          </Panel>
        </>
      )}
    </QueryView>
  )
}
