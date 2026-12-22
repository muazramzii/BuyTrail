import { useList } from '@/api/hooks'
import type { PagedResultOfInvoiceListItem } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { ButtonLink } from '@/components/button'
import { Pagination } from '@/components/data-table'
import { DateFilter, DepartmentFilter, FilterBar, SearchBox } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { FilterTabs } from '@/components/tabs'
import { useListParams } from '@/lib/use-list-params'
import { InvoiceTable } from './invoice-table'

const staff = [
  { value: '', label: 'All' }, { value: 'Exception', label: 'Exceptions' }, { value: 'CorrectionRequired', label: 'With supplier' }, { value: 'PendingPaymentApproval,ApprovedForPayment,PartiallyPaid', label: 'To pay' },
  { value: 'Paid', label: 'Paid' }, { value: 'Rejected', label: 'Rejected' },
]
const supplier = [
  { value: '', label: 'All' }, { value: 'Draft,CorrectionRequired', label: 'To finish' }, { value: 'Submitted,Matching,Matched,Exception,PendingPaymentApproval', label: 'In review' },
  { value: 'ApprovedForPayment,PartiallyPaid', label: 'Awaiting payment' }, { value: 'Paid', label: 'Paid' }, { value: 'Rejected', label: 'Rejected' },
]

export default function Invoices() {
  const { user, can } = useAuth()
  const list = useListParams(['departmentId', 'from', 'to'])
  const page = useList<PagedResultOfInvoiceListItem>('/invoices', list.query)
  const external = !!user!.supplierId
  const create = can('invoices.submit') && <ButtonLink to="/invoices/new" variant="primary">New invoice</ButtonLink>
  return (
    <>
      <PageHeader title="Invoices" actions={create} />
      <Panel flush>
        <FilterTabs label="Status" options={external ? supplier : staff} value={list.values.status ?? ''} onChange={(status) => list.set({ status })} />
        <FilterBar list={list}>
          <SearchBox list={list} placeholder={external ? 'Invoice or order number' : 'Invoice, order or supplier'} />
          {can('lookups.view') && <DepartmentFilter list={list} />}
          <DateFilter list={list} from="Invoice date from" to="Invoice date to" />
        </FilterBar>
        <QueryView query={page} what="invoices" rows={8}>
          {(data) => data.items.length === 0 ? (
            <Empty title={list.filtered ? 'No invoices match these filters' : 'No invoices yet'}>{list.filtered ? undefined : external ? 'You can bill an order once the buyer has accepted goods on it.' : 'Suppliers submit invoices through their portal.'}</Empty>
          ) : <><InvoiceTable rows={data.items} sort={list.values.sort} onSort={(sort) => list.set({ sort })} /><Pagination {...data} onPage={(p) => list.set({ page: String(p) })} /></>}
        </QueryView>
      </Panel>
    </>
  )
}
