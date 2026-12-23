import { Download } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { download } from '@/api/client'
import { useList } from '@/api/hooks'
import type { CommitmentRow, CycleTimeRow, SpendingRow, SupplierPerformanceRow } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Button } from '@/components/button'
import { DataTable, type Column } from '@/components/data-table'
import { Field } from '@/components/field'
import { DateFilter, DepartmentFilter, FilterBar } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { FilterTabs } from '@/components/tabs'
import { useToast } from '@/components/toast'
import { formatDate, formatMoney, formatPercent, today } from '@/lib/format'
import { sum } from '@/lib/money'
import { useListParams } from '@/lib/use-list-params'

type List = ReturnType<typeof useListParams>
const days = (value: number | null) => (value === null ? <span className="text-muted">Not yet</span> : `${value.toFixed(1)} days`)
const rate = (value: number | null) => (value === null ? <span className="text-muted">No data</span> : formatPercent(value))
const average = (values: Array<number | null>) => {
  const known = values.filter((v) => v !== null)
  return known.length ? known.reduce((a, b) => a + b, 0) / known.length : null
}

function useReport<T>(name: string, list: List, dated = true) {
  const { from, to, departmentId } = list.values
  return useList<T[]>(`/reports/${name}`, dated ? { from, to, departmentId } : { departmentId })
}

function Summary({ items }: { items: Array<[string, ReactNode]> }) {
  return (
    <dl className="flex flex-wrap gap-x-10 gap-y-3 border-b border-line px-4 py-3">
      {items.map(([label, value]) => <div key={label}><dt className="text-[0.8125rem] text-muted">{label}</dt><dd className="num text-base font-semibold">{value}</dd></div>)}
    </dl>
  )
}

const groups = [['department', 'Department'], ['category', 'Category'], ['supplier', 'Supplier']] as const

function Spending({ list }: { list: List }) {
  const query = useReport<SpendingRow>('spending', list)
  const [group, setGroup] = useState<(typeof groups)[number][0]>('department')
  return (
    <QueryView query={query} what="spending" rows={6}>
      {(rows) => {
        if (rows.length === 0) return <Empty title="No payments in this period">Widen the dates or choose another department.</Empty>
        const total = sum(rows.map((r) => r.amount))
        const names = [...new Set(rows.map((r) => r[group]))]
        const grouped = names.map((name) => {
          const own = rows.filter((r) => r[group] === name)
          return { name, amount: sum(own.map((r) => r.amount)), payments: own.reduce((t, r) => t + r.payments, 0) }
        }).sort((a, b) => b.amount - a.amount)
        return (
          <>
            <Summary items={[['Paid in this period', formatMoney(total)], ['Payments', rows.reduce((t, r) => t + r.payments, 0)]]} />
            <div className="max-w-60 p-4 pb-2">
              <Field label="Group by">{(c) => <select {...c} value={group} onChange={(e) => setGroup(e.target.value as typeof group)}>{groups.map(([key, label]) => <option key={key} value={key}>{label}</option>)}</select>}</Field>
            </div>
            <DataTable caption="Spending" rows={grouped} rowKey={(r) => r.name} columns={[
              { header: groups.find(([key]) => key === group)![1], lead: true, cell: (r) => <span className="font-medium">{r.name}</span> },
              { header: 'Share', cell: (r) => { const share = (r.amount / total) * 100; return <span className="flex w-40 items-center gap-2 md:w-full"><span aria-hidden className="h-2.5 grow bg-page"><span className="block h-full rounded-r-xs bg-brand" style={{ width: `${share}%` }} /></span><span className="num w-12 shrink-0 text-right">{formatPercent(share)}</span></span> } },
              { header: 'Payments', align: 'right', cell: (r) => r.payments },
              { header: 'Paid', align: 'right', cell: (r) => <span className="font-semibold">{formatMoney(r.amount)}</span> },
            ]} />
          </>
        )
      }}
    </QueryView>
  )
}

function Performance({ list }: { list: List }) {
  const query = useReport<SupplierPerformanceRow>('supplier-performance', list)
  return (
    <QueryView query={query} what="supplier performance" rows={6}>
      {(rows) => rows.length === 0 ? <Empty title="No supplier activity in this period">Widen the dates or choose another department.</Empty> : (
        <DataTable caption="Supplier performance" rows={rows} rowKey={(r) => r.supplier} columns={[
          { header: 'Supplier', lead: true, cell: (r) => <span className="font-medium">{r.supplier}</span> },
          { header: 'Quoted', align: 'right', cell: (r) => <>{r.quotations} of {r.invitations}<span className="block text-[0.8125rem] text-muted">{r.invitations > 0 ? formatPercent(r.responseRate) : 'Not invited'}</span></> },
          { header: 'Awards', align: 'right', cell: (r) => r.awards },
          { header: 'Order value', align: 'right', cell: (r) => <>{formatMoney(r.orderValue)}<span className="block text-[0.8125rem] text-muted">{r.orders} order{r.orders === 1 ? '' : 's'}</span></> },
          { header: 'On time', align: 'right', cell: (r) => rate(r.onTimeRate) },
          { header: 'Rejected goods', align: 'right', cell: (r) => rate(r.rejectionRate) },
          { header: 'Invoice exceptions', align: 'right', cell: (r) => `${r.invoiceExceptions} of ${r.invoices}` },
        ]} />
      )}
    </QueryView>
  )
}

function CycleTime({ list }: { list: List }) {
  const query = useReport<CycleTimeRow>('cycle-time', list)
  return (
    <QueryView query={query} what="cycle times" rows={6}>
      {(rows) => rows.length === 0 ? <Empty title="No requests were submitted in this period">Widen the dates or choose another department.</Empty> : (
        <>
          <Summary items={[
            ['Average approval', days(average(rows.map((r) => r.approvalDays)))], ['Average sourcing', days(average(rows.map((r) => r.sourcingDays)))],
            ['Average delivery', days(average(rows.map((r) => r.deliveryDays)))], ['Average, request to delivery', days(average(rows.map((r) => r.totalDays)))],
          ]} />
          <DataTable caption="Cycle time per request" rows={rows} rowKey={(r) => r.requisitionId} columns={[
            { header: 'Request', lead: true, cell: (r) => <><Link className="link num" to={`/requisitions/${r.requisitionId}`}>{r.reference}</Link><span className="block">{r.title}</span></> },
            { header: 'Department', cell: (r) => r.department }, { header: 'Submitted', cell: (r) => <span className="num whitespace-nowrap">{formatDate(r.submittedAt)}</span> },
            { header: 'Approval', align: 'right', cell: (r) => days(r.approvalDays) }, { header: 'Sourcing', align: 'right', cell: (r) => days(r.sourcingDays) },
            { header: 'Delivery', align: 'right', cell: (r) => days(r.deliveryDays) }, { header: 'Total', align: 'right', cell: (r) => <span className="font-semibold">{days(r.totalDays)}</span> },
          ]} />
        </>
      )}
    </QueryView>
  )
}

function Commitments({ list }: { list: List }) {
  const { can } = useAuth()
  const query = useReport<CommitmentRow>('commitments', list, false)
  const columns: Column<CommitmentRow>[] = [
    { header: 'Order', lead: true, cell: (r) => <>{can('orders.view') ? <Link className="link num" to={`/purchase-orders/${r.orderId}`}>{r.reference}</Link> : <span className="num">{r.reference}</span>}<span className="block">{r.title}</span></> },
    { header: 'Supplier', cell: (r) => <>{r.supplier}<span className="block text-[0.8125rem] text-muted">For {r.department}</span></> },
    { header: 'Delivery due', cell: (r) => <><span className="num whitespace-nowrap">{formatDate(r.expectedDeliveryDate)}</span>{r.daysOverdue > 0 && <span className="block text-[0.8125rem] font-medium text-bad">{r.daysOverdue} day{r.daysOverdue === 1 ? '' : 's'} late</span>}</> },
    { header: 'Paid', align: 'right', cell: (r) => formatMoney(r.paid) },
    { header: 'Still committed', align: 'right', cell: (r) => <span className="font-semibold">{formatMoney(r.outstanding)}</span> },
    { header: 'Status', cell: (r) => <StatusBadge status={r.status} /> },
  ]
  return (
    <QueryView query={query} what="commitments" rows={6}>
      {(rows) => rows.length === 0 ? <Empty title="No open commitments">Every issued order has been paid or closed.</Empty> : (
        <><Summary items={[['Still committed', formatMoney(sum(rows.map((r) => r.outstanding)))], ['Open orders', rows.length], ['Late deliveries', rows.filter((r) => r.daysOverdue > 0).length]]} />
          <DataTable caption="Open commitments" rows={rows} rowKey={(r) => r.orderId} columns={columns} /></>
      )}
    </QueryView>
  )
}

const reports = [
  { value: '', label: 'Spending', path: 'spending', question: 'Where did the money go?', View: Spending },
  { value: 'suppliers', label: 'Supplier performance', path: 'supplier-performance', question: 'Which suppliers respond, deliver on time and bill correctly?', View: Performance },
  { value: 'cycle', label: 'Cycle time', path: 'cycle-time', question: 'How long does a request take, and where does it wait?', View: CycleTime },
  { value: 'commitments', label: 'Commitments', path: 'commitments', question: 'What have we ordered but not paid yet?', View: Commitments },
]

export default function Reports() {
  const toast = useToast()
  const list = useListParams(['report', 'from', 'to', 'departmentId'])
  const [busy, setBusy] = useState(false)
  const report = reports.find((r) => r.value === list.values.report) ?? reports[0]!
  const dated = report.path !== 'commitments'
  const { from, to, departmentId } = list.values
  const save = async () => {
    setBusy(true)
    await download(`/reports/${report.path}/export`, dated ? { from, to, departmentId } : { departmentId }).catch((e: Error) => toast.error(e.message))
    setBusy(false)
  }
  const filters = { ...list, filtered: !!(from || to || departmentId), clear: () => list.set({ from: '', to: '', departmentId: '' }) }
  return (
    <>
      <PageHeader title="Reports" actions={<Button busy={busy} icon={<Download aria-hidden className="size-4" />} onClick={() => void save()}>Export CSV</Button>} />
      <Panel flush>
        <FilterTabs label="Report" options={reports} value={report.value} onChange={(value) => list.set({ report: value })} />
        <FilterBar list={filters}>{dated && <DateFilter list={list} />}<DepartmentFilter list={list} /></FilterBar>
        <p className="border-b border-line px-4 py-3"><strong className="font-semibold">{report.question}</strong> <span className="text-muted">{dated ? `From ${formatDate(from || `${(to || today()).slice(0, 4)}-01-01`)} to ${formatDate(to || today())}.` : 'All open orders, as of now.'}</span></p>
        <report.View list={list} />
      </Panel>
    </>
  )
}
