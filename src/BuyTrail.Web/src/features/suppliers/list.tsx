import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useList, useLookups } from '@/api/hooks'
import type { PagedResultOfSupplierDto } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Button } from '@/components/button'
import { DataTable, Pagination } from '@/components/data-table'
import { FilterBar, SearchBox, SelectFilter } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { useListParams } from '@/lib/use-list-params'
import { SupplierDialog } from './supplier-dialog'

export default function Suppliers() {
  const { can } = useAuth()
  const manage = can('suppliers.manage')
  const list = useListParams(['categoryId'])
  const lookups = useLookups()
  const page = useList<PagedResultOfSupplierDto>('/suppliers', list.query)
  const [adding, setAdding] = useState(false)

  return (
    <>
      <PageHeader title="Suppliers" actions={manage && <Button variant="primary" onClick={() => setAdding(true)}>Add supplier</Button>}>Only active suppliers approved for a category can be invited to quote in it.</PageHeader>
      <Panel flush>
        <FilterBar list={list}>
          <SearchBox list={list} placeholder="Name, code or email" />
          <SelectFilter list={list} name="categoryId" label="Category" all="All categories" options={(lookups.data?.categories ?? []).map((c) => ({ value: c.id, label: c.name }))} />
          <SelectFilter list={list} name="status" label="Status" all="Any status" options={[{ value: 'Active', label: 'Active' }, { value: 'Suspended', label: 'Suspended' }]} />
        </FilterBar>
        <QueryView query={page} what="suppliers" rows={8}>
          {(data) => data.items.length === 0 ? <Empty title={list.filtered ? 'No suppliers match these filters' : 'No suppliers yet'}>{list.filtered ? undefined : 'Add the first supplier to start asking for quotations.'}</Empty> : (
            <>
              <DataTable caption="Suppliers" rows={data.items} rowKey={(s) => s.id} sort={list.values.sort} onSort={(sort) => list.set({ sort })} columns={[
                { header: 'Supplier', sort: 'name', lead: true, cell: (s) => <><Link className="link" to={`/suppliers/${s.id}`}>{s.name}</Link><span className="block text-[0.8125rem] text-muted">{s.code}, {s.registrationNo}</span></> },
                { header: 'Contact', cell: (s) => <>{s.contactName}<span className="block text-[0.8125rem] text-muted">{s.email}</span></> },
                { header: 'Categories', cell: (s) => s.categoryNames.join(', ') || <span className="text-muted">None approved</span> },
                { header: 'Portal users', align: 'right', cell: (s) => s.userCount },
                { header: 'Status', sort: 'status', cell: (s) => <StatusBadge status={s.status} /> },
              ]} />
              <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
            </>
          )}
        </QueryView>
      </Panel>
      {adding && <SupplierDialog onClose={() => setAdding(false)} />}
    </>
  )
}
