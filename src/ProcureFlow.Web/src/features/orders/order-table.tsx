import { Link } from 'react-router-dom'
import type { OrderListItem } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { DataTable } from '@/components/data-table'
import { StatusBadge } from '@/components/status'
import { formatDate, formatMoney, formatPercent } from '@/lib/format'

export function OrderTable({ rows, sort, onSort }: { rows: OrderListItem[]; sort?: string; onSort?: (sort: string) => void }) {
  const internal = !useAuth().user?.supplierId
  return (
    <DataTable<OrderListItem> caption="Purchase orders" rows={rows} rowKey={(o) => o.id} sort={sort} onSort={onSort} columns={[
      { header: 'Order', sort: 'reference', lead: true, cell: (o) => <><Link className="link num" to={`/purchase-orders/${o.id}`}>{o.reference}</Link><span className="block [overflow-wrap:anywhere]">{o.title}</span></> },
      ...(internal ? [{ header: 'Supplier', sort: 'supplier', cell: (o: OrderListItem) => <>{o.supplierName}<span className="block text-[0.8125rem] text-muted">For {o.departmentName}</span></> }] : []),
      { header: 'Delivery due', cell: (o) => <span className="num whitespace-nowrap">{formatDate(o.expectedDeliveryDate)}</span> },
      { header: 'Accepted', align: 'right', cell: (o) => formatPercent(o.orderedQuantity > 0 ? (o.acceptedQuantity / o.orderedQuantity) * 100 : 0) },
      { header: 'Total', sort: 'total', align: 'right', cell: (o) => formatMoney(o.total) },
      { header: 'Status', sort: 'status', cell: (o) => <StatusBadge status={o.status} /> },
    ]} />
  )
}
