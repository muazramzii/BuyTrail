import { Link } from 'react-router-dom'
import type { InvoiceListItem } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { DataTable } from '@/components/data-table'
import { StatusBadge } from '@/components/status'
import { formatDate, formatMoney } from '@/lib/format'

export function InvoiceTable({ rows, sort, onSort, caption = 'Invoices' }: { rows: InvoiceListItem[]; sort?: string; onSort?: (sort: string) => void; caption?: string }) {
  const internal = !useAuth().user?.supplierId
  return (
    <DataTable<InvoiceListItem> caption={caption} rows={rows} rowKey={(i) => i.id} sort={sort} onSort={onSort} columns={[
      { header: 'Invoice', sort: 'reference', lead: true, cell: (i) => <><Link className="link num" to={`/invoices/${i.id}`}>{i.reference}</Link><span className="block text-[0.8125rem] text-muted [overflow-wrap:anywhere]">Supplier number {i.supplierInvoiceNo}</span></> },
      ...(internal ? [{ header: 'Supplier', sort: 'supplier', cell: (i: InvoiceListItem) => i.supplierName }] : []),
      { header: 'Order', cell: (i) => <Link className="link num" to={`/purchase-orders/${i.purchaseOrderId}`}>{i.orderReference}</Link> },
      { header: 'Invoice date', sort: 'invoiceDate', cell: (i) => <span className="num whitespace-nowrap">{formatDate(i.invoiceDate)}</span> },
      { header: 'Total', sort: 'total', align: 'right', cell: (i) => formatMoney(i.total) },
      { header: 'Unpaid', align: 'right', cell: (i) => formatMoney(i.outstandingAmount) },
      { header: 'Status', sort: 'status', cell: (i) => <StatusBadge status={i.status} /> },
    ]} />
  )
}
