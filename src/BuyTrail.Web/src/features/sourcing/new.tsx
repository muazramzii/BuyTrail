import { Link, useNavigate } from 'react-router-dom'
import { useCommand, useList } from '@/api/hooks'
import type { PagedResultOfRequisitionListItem, RequisitionListItem, RfqDto } from '@/api/types'
import { Button } from '@/components/button'
import { DataTable, Pagination } from '@/components/data-table'
import { DepartmentFilter, FilterBar, SearchBox } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { formatDate, formatMoney } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

export default function NewRfq() {
  const navigate = useNavigate()
  const list = useListParams(['departmentId'])
  const page = useList<PagedResultOfRequisitionListItem>('/requisitions', { ...list.query, sourceable: true })
  const create = useCommand<RfqDto>({ success: (r) => `${r.reference} was created as a draft.`, onSuccess: (r) => navigate(`/rfqs/${r.id}`) })
  const starting = (r: RequisitionListItem) => create.isPending && (create.variables.body as { requisitionId: string }).requisitionId === r.id
  return (
    <>
      <PageHeader title="Start an RFQ">Choose an approved request that has not been sourced yet.</PageHeader>
      <Panel flush>
        <FilterBar list={list}><SearchBox list={list} placeholder="Number, title or requester" /><DepartmentFilter list={list} /></FilterBar>
        <QueryView query={page} what="approved requests">
          {(data) => data.items.length === 0 ? <Empty title={list.filtered ? 'No approved requests match' : 'No requests are waiting to be sourced'}>{list.filtered ? undefined : 'Requests appear here once finance has approved them.'}</Empty> : (
            <>
              <DataTable caption="Approved requests" rows={data.items} rowKey={(r) => r.id} columns={[
                { header: 'Request', lead: true, cell: (r) => <><Link className="link num" to={`/requisitions/${r.id}`}>{r.reference}</Link><span className="block">{r.title}</span></> },
                { header: 'Department', cell: (r) => <>{r.departmentName}<span className="block text-[0.8125rem] text-muted">{r.categoryName}</span></> },
                { header: 'Needed by', cell: (r) => <span className="num">{formatDate(r.requiredDate)}</span> },
                { header: 'Reserved', align: 'right', cell: (r) => formatMoney(r.total) },
                { header: 'Action', action: true, cell: (r) => <Button busy={starting(r)} disabled={create.isPending} aria-label={`Start RFQ for ${r.reference}`} onClick={() => create.mutate({ path: '/rfqs', body: { requisitionId: r.id } })}>Start RFQ</Button> },
              ]} />
              <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
            </>
          )}
        </QueryView>
      </Panel>
    </>
  )
}
