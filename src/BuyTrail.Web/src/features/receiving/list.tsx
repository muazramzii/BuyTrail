import { Link } from 'react-router-dom'
import { useList } from '@/api/hooks'
import type { PagedResultOfOrderListItem, PagedResultOfReceiptListItem } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { ButtonLink } from '@/components/button'
import { DataTable, Pagination } from '@/components/data-table'
import { DateFilter, DepartmentFilter, FilterBar, SearchBox } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { FilterTabs } from '@/components/tabs'
import { formatDate, formatQuantity } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

const tabs = [{ value: '', label: 'All' }, { value: 'Draft', label: 'Drafts' }, { value: 'Posted', label: 'Posted' }, { value: 'Reversed', label: 'Reversed' }]

export default function Receipts() {
  const { can } = useAuth()
  const list = useListParams(['departmentId', 'from', 'to'])
  const page = useList<PagedResultOfReceiptListItem>('/goods-receipts', list.query)
  const record = can('receipts.manage') && <ButtonLink to="/receiving/new" variant="primary">Record delivery</ButtonLink>
  return (
    <>
      <PageHeader title="Receiving" actions={record} />
      <Panel flush>
        <FilterTabs label="Status" options={tabs} value={list.values.status ?? ''} onChange={(status) => list.set({ status })} />
        <FilterBar list={list}>
          <SearchBox list={list} placeholder="Receipt, order or supplier" /><DepartmentFilter list={list} /><DateFilter list={list} from="Received from" to="Received to" />
        </FilterBar>
        <QueryView query={page} what="receipts" rows={8}>
          {(data) => data.items.length === 0 ? <Empty title={list.filtered ? 'No receipts match these filters' : 'No deliveries recorded yet'}>{list.filtered ? undefined : 'Deliveries are recorded against an issued purchase order.'}</Empty> : (
            <>
              <DataTable caption="Goods receipts" rows={data.items} rowKey={(r) => r.id} sort={list.values.sort} onSort={(sort) => list.set({ sort })} columns={[
                { header: 'Receipt', sort: 'reference', lead: true, cell: (r) => <><Link className="link num" to={`/receiving/${r.id}`}>{r.reference}</Link><span className="block [overflow-wrap:anywhere]">{r.title}</span></> },
                { header: 'Order', cell: (r) => <><span className="num">{r.orderReference}</span><span className="block text-[0.8125rem] text-muted">{r.supplierName}</span></> },
                { header: 'Received', sort: 'receivedDate', cell: (r) => <span className="num whitespace-nowrap">{formatDate(r.receivedDate)}</span> },
                { header: 'Accepted', align: 'right', cell: (r) => formatQuantity(r.accepted) },
                { header: 'Rejected', align: 'right', cell: (r) => (r.rejected > 0 ? <span className="text-bad">{formatQuantity(r.rejected)}</span> : '0') },
                { header: 'Status', sort: 'status', cell: (r) => <StatusBadge status={r.status} /> },
              ]} />
              <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
            </>
          )}
        </QueryView>
      </Panel>
    </>
  )
}

/** First step of a new receipt or invoice when it was not started from an order. */
export function OrderPicker({ status, title, action, to, empty }: { status: string; title: string; action: string; to: (orderId: string) => string; empty: string }) {
  const list = useListParams()
  const orders = useList<PagedResultOfOrderListItem>('/purchase-orders', { ...list.query, status })
  return (
    <>
      <PageHeader title={title}>Choose the purchase order first.</PageHeader>
      <Panel flush>
        <FilterBar list={list}><SearchBox list={list} placeholder="Order number, title or supplier" /></FilterBar>
        <QueryView query={orders} what="orders">
          {(data) => data.items.length === 0 ? <Empty title={list.filtered ? 'No orders match' : empty} /> : (
            <>
              <DataTable caption="Purchase orders" rows={data.items} rowKey={(o) => o.id} columns={[
                { header: 'Order', lead: true, cell: (o) => <><Link className="link num" to={`/purchase-orders/${o.id}`}>{o.reference}</Link><span className="block">{o.title}</span></> },
                { header: 'Supplier', cell: (o) => o.supplierName },
                { header: 'Delivery due', cell: (o) => <span className="num">{formatDate(o.expectedDeliveryDate)}</span> },
                { header: 'Accepted so far', align: 'right', cell: (o) => `${formatQuantity(o.acceptedQuantity)} of ${formatQuantity(o.orderedQuantity)}` },
                { header: 'Action', action: true, cell: (o) => <ButtonLink to={to(o.id)} aria-label={`${action} for ${o.reference}`}>{action}</ButtonLink> },
              ]} />
              <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
            </>
          )}
        </QueryView>
      </Panel>
    </>
  )
}
