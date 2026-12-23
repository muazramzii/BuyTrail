import { useList } from '@/api/hooks'
import type { PagedResultOfInvoiceListItem } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Pagination } from '@/components/data-table'
import { FilterBar, SearchBox } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { FilterTabs } from '@/components/tabs'
import { useListParams } from '@/lib/use-list-params'
import { InvoiceTable } from './invoice-table'

const tabs = [
  { value: '', label: 'Ready to pay', status: 'ApprovedForPayment,PartiallyPaid', empty: 'Nothing is waiting to be paid' },
  { value: 'approval', label: 'Waiting for approval', status: 'PendingPaymentApproval', empty: 'No payments are waiting for approval' },
  { value: 'paid', label: 'Paid', status: 'Paid', empty: 'No invoices have been paid in full yet' },
]

export default function Payments() {
  const { can } = useAuth()
  const list = useListParams()
  const tab = tabs.find((t) => t.value === (list.values.status ?? '')) ?? tabs[0]!
  const page = useList<PagedResultOfInvoiceListItem>('/payments', { ...list.query, status: tab.status })
  return (
    <>
      <PageHeader title="Payments">{can('payments.record') ? 'Pay through your bank first, then open the invoice here and record the payment.' : undefined}</PageHeader>
      <Panel flush>
        <FilterTabs label="Payment stage" options={tabs} value={tab.value} onChange={(status) => list.set({ status })} />
        <FilterBar list={list}><SearchBox list={list} placeholder="Invoice, order or supplier" /></FilterBar>
        <QueryView query={page} what="payments" rows={6}>
          {(data) => data.items.length === 0 ? <Empty title={list.values.search ? 'No invoices match' : tab.empty} /> : (
            <><InvoiceTable caption={tab.label} rows={data.items} sort={list.values.sort} onSort={(sort) => list.set({ sort })} /><Pagination {...data} onPage={(p) => list.set({ page: String(p) })} /></>
          )}
        </QueryView>
      </Panel>
    </>
  )
}
