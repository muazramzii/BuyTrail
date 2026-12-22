import { useList } from '@/api/hooks'
import type { PagedResultOfOrderListItem } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Pagination } from '@/components/data-table'
import { DateFilter, DepartmentFilter, FilterBar, SearchBox } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { FilterTabs } from '@/components/tabs'
import { useListParams } from '@/lib/use-list-params'
import { OrderTable } from './order-table'

const staff = [
  { value: '', label: 'All' }, { value: 'Draft,PendingApproval', label: 'Preparing' }, { value: 'Issued,Acknowledged,PartiallyReceived,Received,Declined', label: 'Open' },
  { value: 'Closed', label: 'Closed' }, { value: 'Cancelled', label: 'Cancelled' },
]
const supplier = [
  { value: '', label: 'All' }, { value: 'Issued', label: 'To acknowledge' }, { value: 'Acknowledged,PartiallyReceived,Received', label: 'In progress' },
  { value: 'Closed', label: 'Closed' }, { value: 'Declined,Cancelled', label: 'Declined or cancelled' },
]

export default function Orders() {
  const { user, can } = useAuth()
  const list = useListParams(['departmentId', 'from', 'to'])
  const page = useList<PagedResultOfOrderListItem>('/purchase-orders', list.query)
  const external = !!user!.supplierId
  return (
    <>
      <PageHeader title="Purchase orders" />
      <Panel flush>
        <FilterTabs label="Status" options={external ? supplier : staff} value={list.values.status ?? ''} onChange={(status) => list.set({ status })} />
        <FilterBar list={list}>
          <SearchBox list={list} placeholder="Number, title or supplier" />
          {can('lookups.view') && <DepartmentFilter list={list} />}
          <DateFilter list={list} from="Created from" to="Created to" />
        </FilterBar>
        <QueryView query={page} what="purchase orders" rows={8}>
          {(data) => data.items.length === 0 ? (
            <Empty title={list.filtered ? 'No orders match these filters' : 'No purchase orders yet'}>
              {list.filtered ? undefined : external ? 'Orders appear here once a quotation of yours is awarded and the order is issued.' : 'An order is created from an approved award on an RFQ.'}
            </Empty>
          ) : <><OrderTable rows={data.items} sort={list.values.sort} onSort={(sort) => list.set({ sort })} /><Pagination {...data} onPage={(p) => list.set({ page: String(p) })} /></>}
        </QueryView>
      </Panel>
    </>
  )
}
