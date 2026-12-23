import { Link } from 'react-router-dom'
import { useList } from '@/api/hooks'
import type { PagedResultOfRfqListItem } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { ButtonLink } from '@/components/button'
import { DataTable, Pagination } from '@/components/data-table'
import { DepartmentFilter, FilterBar, SearchBox } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { FilterTabs } from '@/components/tabs'
import { formatDateTime } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

const tabs = [
  { value: '', label: 'All' }, { value: 'Draft', label: 'Drafts' }, { value: 'Open', label: 'Open' }, { value: 'Closed,Evaluated', label: 'To evaluate or award' },
  { value: 'Awarded', label: 'Awarded' }, { value: 'Cancelled', label: 'Cancelled' },
]

export default function RfqList() {
  const { can } = useAuth()
  const list = useListParams(['departmentId'])
  const page = useList<PagedResultOfRfqListItem>('/rfqs', list.query)
  const create = can('rfqs.manage') && <ButtonLink to="/rfqs/new" variant="primary">New RFQ</ButtonLink>
  return (
    <>
      <PageHeader title="Requests for quotation" actions={create} />
      <Panel flush>
        <FilterTabs label="Status" options={tabs} value={list.values.status ?? ''} onChange={(status) => list.set({ status })} />
        <FilterBar list={list}><SearchBox list={list} placeholder="Number or title" /><DepartmentFilter list={list} /></FilterBar>
        <QueryView query={page} what="RFQs" rows={8}>
          {(data) => data.items.length === 0 ? <Empty title={list.filtered ? 'No RFQs match these filters' : 'No RFQs yet'} action={!list.filtered && create}>{list.filtered ? undefined : 'An RFQ starts from an approved purchase request.'}</Empty> : (
            <>
              <DataTable caption="Requests for quotation" rows={data.items} rowKey={(r) => r.id} sort={list.values.sort} onSort={(sort) => list.set({ sort })} columns={[
                { header: 'RFQ', sort: 'reference', lead: true, cell: (r) => <><Link className="link num" to={`/rfqs/${r.id}`}>{r.reference}</Link><span className="block [overflow-wrap:anywhere]">{r.title}</span></> },
                { header: 'Department', cell: (r) => <>{r.departmentName}<span className="block text-[0.8125rem] text-muted">{r.categoryName}</span></> },
                { header: 'Quotes received', align: 'right', cell: (r) => `${r.quotedCount} of ${r.invitedCount}` },
                { header: 'Deadline', sort: 'deadline', cell: (r) => <span className="num">{formatDateTime(r.deadline)}</span> },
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
