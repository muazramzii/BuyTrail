import { useState } from 'react'
import { useParams } from 'react-router-dom'
import { useGet, useList } from '@/api/hooks'
import type { PagedResultOfOrderListItem, SupplierDto } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Button } from '@/components/button'
import { Pagination } from '@/components/data-table'
import { Facts, PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { OrderTable } from '@/features/orders/order-table'
import { useListParams } from '@/lib/use-list-params'
import { SupplierDialog } from './supplier-dialog'

function SupplierOrders({ id }: { id: string }) {
  const list = useListParams()
  const orders = useList<PagedResultOfOrderListItem>('/purchase-orders', { ...list.query, supplierId: id })
  return (
    <QueryView query={orders} what="orders">
      {(data) => data.items.length === 0 ? <Empty title="No purchase orders with this supplier" /> : <><OrderTable rows={data.items} /><Pagination {...data} onPage={(p) => list.set({ page: String(p) })} /></>}
    </QueryView>
  )
}

export default function SupplierDetail() {
  const { id } = useParams()
  const { can } = useAuth()
  const query = useGet<SupplierDto>(`/suppliers/${id}`)
  const [editing, setEditing] = useState(false)
  return (
    <QueryView query={query} what="supplier" rows={6}>
      {(s) => (
        <>
          <PageHeader title={s.name} reference={s.code} status={<StatusBadge status={s.status} />} actions={can('suppliers.manage') && <Button onClick={() => setEditing(true)}>Edit supplier</Button>} />
          <Panel className="mb-5">
            <Facts columns={3} items={[
              ['Registration number', s.registrationNo], ['Tax number', s.taxNo], ['Portal users', s.userCount || 'None. An administrator can add one.'],
              ['Contact', s.contactName], ['Email', <a className="link" href={`mailto:${s.email}`}>{s.email}</a>], ['Phone', s.phone],
              ['Address', s.address], ['Approved categories', s.categoryNames.join(', ') || 'None'],
            ]} />
          </Panel>
          {can('orders.view') && <Panel title="Purchase orders" flush><SupplierOrders id={s.id} /></Panel>}
          {editing && <SupplierDialog supplier={s} onClose={() => setEditing(false)} />}
        </>
      )}
    </QueryView>
  )
}
