import { Link } from 'react-router-dom'
import { useList, useLookups } from '@/api/hooks'
import type { PagedResultOfRequisitionListItem } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Button, ButtonLink } from '@/components/button'
import { DataTable, Pagination } from '@/components/data-table'
import { DateFilter, DepartmentFilter, FilterBar, SearchBox, SelectFilter } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { FilterTabs } from '@/components/tabs'
import { formatDate, formatMoney } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

const tabs = [
  { value: '', label: 'All' }, { value: 'Draft', label: 'Drafts' }, { value: 'PendingManager,PendingFinance', label: 'In approval' },
  { value: 'RevisionRequired', label: 'Changes requested' }, { value: 'Approved', label: 'Approved' }, { value: 'Rejected,Cancelled', label: 'Rejected or cancelled' },
]

export default function RequisitionList() {
  const { can } = useAuth()
  const list = useListParams(['departmentId', 'categoryId', 'from', 'to', 'mine'])
  const lookups = useLookups()
  const page = useList<PagedResultOfRequisitionListItem>('/requisitions', list.query)
  const create = can('requisitions.create') && <ButtonLink to="/requisitions/new" variant="primary">New request</ButtonLink>

  return (
    <>
      <PageHeader title="Purchase requests" actions={create} />
      <Panel flush>
        <FilterTabs label="Status" options={tabs} value={list.values.status ?? ''} onChange={(status) => list.set({ status })} />
        <FilterBar list={list}>
          <SearchBox list={list} placeholder="Number, title or requester" />
          <DepartmentFilter list={list} />
          <SelectFilter list={list} name="categoryId" label="Category" all="All categories" options={(lookups.data?.categories ?? []).map((c) => ({ value: c.id, label: c.name }))} />
          <DateFilter list={list} from="Raised from" to="Raised to" />
          {can('requisitions.create') && <SelectFilter list={list} name="mine" label="Raised by" all="Anyone" options={[{ value: 'true', label: 'Me' }]} />}
        </FilterBar>
        <QueryView query={page} what="requests" rows={8}>
          {(data) => data.items.length === 0 ? (
            list.filtered
              ? <Empty title="No requests match these filters" action={<Button onClick={list.clear}>Clear filters</Button>} />
              : <Empty title="No purchase requests yet" action={create}>Describe what you need and its cost. Your manager and finance decide, then procurement asks suppliers for quotes.</Empty>
          ) : (
            <>
              <DataTable caption="Purchase requests" rows={data.items} rowKey={(r) => r.id} sort={list.values.sort} onSort={(sort) => list.set({ sort })} columns={[
                { header: 'Request', sort: 'reference', lead: true, cell: (r) => <><Link className="link num" to={`/requisitions/${r.id}`}>{r.reference}</Link><span className="block [overflow-wrap:anywhere]">{r.title}</span></> },
                { header: 'Requester', cell: (r) => <>{r.requesterName}<span className="block text-[0.8125rem] text-muted">{r.departmentName}</span></> },
                { header: 'Category', cell: (r) => r.categoryName },
                { header: 'Needed by', cell: (r) => <span className="num whitespace-nowrap">{formatDate(r.requiredDate)}</span> },
                { header: 'Raised', sort: 'createdAt', cell: (r) => <span className="num whitespace-nowrap">{formatDate(r.createdAt)}</span> },
                { header: 'Amount', sort: 'total', align: 'right', cell: (r) => formatMoney(r.total) },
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
