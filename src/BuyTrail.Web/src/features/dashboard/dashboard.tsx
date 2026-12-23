import clsx from 'clsx'
import { lazy, Suspense } from 'react'
import { Link } from 'react-router-dom'
import { useList } from '@/api/hooks'
import type { DashboardAction, DashboardDto, Kpi } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { ButtonLink } from '@/components/button'
import { DataTable } from '@/components/data-table'
import { DateFilter, DepartmentFilter } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, Loading, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { UtilizationBar, UtilizationLegend } from '@/components/utilization'
import { formatAge, formatDate, formatMoney, formatPercent, formatQuantity, formatWholeMoney } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

const SpendingChart = lazy(() => import('./spending-chart'))

function Figures({ kpis }: { kpis: Kpi[] }) {
  return (
    <dl className="panel mb-5 grid grid-cols-1 divide-y divide-line sm:grid-cols-2 sm:divide-y-0 lg:flex lg:divide-x">
      {kpis.map((kpi) => {
        const value = kpi.format === 'money' ? formatWholeMoney(kpi.value) : formatQuantity(kpi.value)
        return (
          <div key={kpi.key} className="flex items-baseline justify-between gap-4 px-4 py-3 sm:block lg:flex-1">
            <dt className="text-quiet">{kpi.label}<span className="block text-[0.8125rem] text-muted">{kpi.hint}</span></dt>
            <dd className="num shrink-0 text-xl font-semibold tracking-tight sm:mt-1">
              {kpi.link ? <Link to={kpi.link} className="rounded-sm underline-offset-4 hover:text-brand hover:underline active:text-brand-dark">{value}</Link> : value}
            </dd>
          </div>
        )
      })}
    </dl>
  )
}

const verbs: Record<string, string> = {
  approval: 'Decide', revision: 'Revise', source: 'Source', evaluate: 'Evaluate', order: 'Order', exception: 'Resolve',
  payment: 'Pay', receive: 'Receive', setup: 'Set up', quote: 'Quote', acknowledge: 'Respond', correct: 'Correct',
}

function Actions({ actions }: { actions: DashboardAction[] }) {
  if (actions.length === 0) return <Empty title="Nothing is waiting for you">New work appears here as soon as it reaches you.</Empty>
  return (
    <ul className="divide-y divide-line">
      {actions.map((action, i) => (
        <li key={i}>
          <Link to={action.link} className="group grid grid-cols-[1fr_auto] gap-x-4 px-4 py-2.5 hover:bg-page active:bg-quiet-tint">
            <span className="min-w-0 [overflow-wrap:anywhere]">
              <span className="block font-medium">{action.title}</span>
              <span className="block text-quiet">{action.detail}</span>
            </span>
            <span className="text-right">
              <span className="block font-medium text-brand group-hover:underline">{verbs[action.kind] ?? 'Open'}</span>
              <span className="num block text-[0.8125rem] text-muted">
                {[action.amount !== null && formatWholeMoney(action.amount), action.since && formatAge(action.since)].filter(Boolean).join(', ')}
              </span>
            </span>
          </Link>
        </li>
      ))}
    </ul>
  )
}

export default function Dashboard() {
  const { user, can } = useAuth()
  const list = useListParams(['from', 'to', 'departmentId'])
  const { from, to, departmentId } = list.values
  const query = useList<DashboardDto>('/dashboard', { from, to, departmentId })
  const dates = { ...list, values: { ...list.values, from: from || query.data?.from || '', to: to || query.data?.to || '' } }

  return (
    <>
      <PageHeader title={`Hello, ${user!.displayName.split(' ')[0]}`}
        actions={can('requisitions.create') && <ButtonLink to="/requisitions/new" variant="primary">New request</ButtonLink>}>
        {user!.supplierName ?? user!.departmentName ?? 'All departments'}
      </PageHeader>
      <div className="mb-4 flex flex-wrap items-end gap-3">
        <DateFilter list={dates} />
        {can('lookups.view') && <DepartmentFilter list={list} />}
      </div>
      <QueryView query={query} what="dashboard" rows={8}>
        {(data) => {
          const wide = data.spending || data.recentRequests
          return (
            <div className={clsx('transition-opacity', query.isPlaceholderData && 'opacity-60')}>
              {data.kpis.length > 0 && <Figures kpis={data.kpis} />}
              <div className={clsx('grid items-start gap-5', wide && 'lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]')}>
                <div className="space-y-5 lg:col-start-2 lg:row-start-1">
                  <Panel title="Waiting for you" flush><Actions actions={data.actions} /></Panel>
                  {data.utilization && (
                    <Panel title={`Budget use, FY${data.fiscalYear}`} note={<UtilizationLegend />}>
                      {data.utilization.length === 0 ? <Empty title="No budgets for this year" /> : (
                        <ul className="space-y-4">
                          {data.utilization.map((b) => (
                            <li key={b.id}>
                              <p className="mb-1 flex items-baseline justify-between gap-4">
                                <Link className="link" to={`/budgets/${b.id}`}>{b.department}, {b.category}</Link>
                                <span className="num shrink-0 text-[0.8125rem] text-quiet">{formatWholeMoney(b.available)} left ({formatPercent(b.allocated ? (b.available / b.allocated) * 100 : 0)})</span>
                              </p>
                              <UtilizationBar label={`${b.department}, ${b.category}`} {...b} />
                            </li>
                          ))}
                        </ul>
                      )}
                    </Panel>
                  )}
                </div>
                {wide && (
                  <div className="min-w-0 space-y-5 lg:col-start-1 lg:row-start-1">
                    {data.spending && (
                      <Panel title="How much was paid each month?" note={`Recorded payments, ${formatDate(data.from)} to ${formatDate(data.to)}`}>
                        <Suspense fallback={<Loading what="chart" rows={6} />}><SpendingChart data={data.spending} /></Suspense>
                      </Panel>
                    )}
                    {data.recentRequests && (
                      <Panel title="Recent requests" flush actions={<Link className="link" to="/requisitions">All requests</Link>}>
                        {data.recentRequests.length === 0 ? <Empty title="No requests in this period">Widen the dates to see earlier ones.</Empty> : (
                          <DataTable caption="Recent requests" rows={data.recentRequests} rowKey={(r) => r.id} columns={[
                            { header: 'Request', lead: true, cell: (r) => <><Link className="link num" to={`/requisitions/${r.id}`}>{r.reference}</Link><span className="block">{r.title}</span></> },
                            { header: 'Requester', cell: (r) => <>{r.requester}<span className="block text-[0.8125rem] text-muted">{r.department}</span></> },
                            { header: 'Amount', align: 'right', cell: (r) => formatMoney(r.total) },
                            { header: 'Status', cell: (r) => <StatusBadge status={r.status} /> },
                          ]} />
                        )}
                      </Panel>
                    )}
                  </div>
                )}
              </div>
            </div>
          )
        }}
      </QueryView>
    </>
  )
}
