import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useCommand, useGet } from '@/api/hooks'
import type { ReceiptDto } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Attachments } from '@/components/attachments'
import { Button, ButtonLink } from '@/components/button'
import { DataTable } from '@/components/data-table'
import { ConfirmDialog } from '@/components/dialog'
import { ItemName } from '@/components/item-table'
import { Facts, Notice, PageHeader, Panel } from '@/components/page'
import { QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { Tabs } from '@/components/tabs'
import { History } from '@/components/timeline'
import { OrderTrail } from '@/components/trail'
import { formatDate, formatDateTime, formatQuantity } from '@/lib/format'

export default function ReceiptDetail() {
  const { id } = useParams()
  const { can } = useAuth()
  const query = useGet<ReceiptDto>(`/goods-receipts/${id}`)
  const [dialog, setDialog] = useState<'post' | 'reverse' | null>(null)
  const done = () => setDialog(null)
  const command = useCommand<ReceiptDto>({ success: (r) => `${r.reference} was ${r.status === 'Posted' ? 'posted' : 'reversed'}.`, onSuccess: done, onError: done })
  return (
    <QueryView query={query} what="receipt" rows={8}>
      {(r) => (
        <>
          <PageHeader title={r.title} reference={r.reference} status={<StatusBadge status={r.status} />} actions={<>
            {r.canReverse && <Button onClick={() => setDialog('reverse')}>Reverse receipt</Button>}
            {r.canEdit && <ButtonLink to={`/receiving/${r.id}/edit`}>Edit</ButtonLink>}
            {r.canPost && <Button variant="primary" onClick={() => setDialog('post')}>Post receipt</Button>}
          </>} />
          {r.status === 'Reversed' && <Notice tone="bad" title={`Reversed by ${r.reversedBy}, ${formatDateTime(r.reversedAt)}`}>{r.reversalReason}</Notice>}
          {r.canEdit && !r.canPost && <Notice tone="wait" title="This draft can no longer be posted">The order is no longer open for deliveries.</Notice>}
          <OrderTrail orderId={r.purchaseOrderId} current={r.id} />
          <Panel className="mb-5">
            <Facts columns={3} items={[
              ['Order', can('orders.view') ? <Link className="link num" to={`/purchase-orders/${r.purchaseOrderId}`}>{r.orderReference}</Link> : r.orderReference], ['Supplier', r.supplierName], ['Date received', formatDate(r.receivedDate)],
              ['Delivery note', r.deliveryNoteNo || 'None'], ['Recorded by', `${r.createdBy}, ${formatDateTime(r.createdAt)}`], ['Posted by', r.postedBy ? `${r.postedBy}, ${formatDateTime(r.postedAt)}` : 'Not posted yet'],
              r.notes ? ['Notes', r.notes] : null,
            ]} />
          </Panel>
          <Panel flush>
            <Tabs label="Receipt details" tabs={[
              {
                key: 'items', label: 'Items', count: r.lines.length, content: <DataTable caption="Items received" rows={r.lines} rowKey={(l) => String(l.lineNo)} columns={[
                  { header: 'Item', lead: true, cell: (l) => <ItemName lineNo={l.lineNo} description={l.description} /> },
                  { header: 'Ordered', align: 'right', cell: (l) => `${formatQuantity(l.ordered)} ${l.unitCode}` },
                  { header: 'Accepted before', align: 'right', cell: (l) => formatQuantity(l.previouslyAccepted) },
                  { header: 'Accepted here', align: 'right', cell: (l) => <strong>{formatQuantity(l.acceptedQuantity)}</strong> },
                  { header: 'Rejected', align: 'right', cell: (l) => l.rejectedQuantity > 0 ? <span className="text-bad">{formatQuantity(l.rejectedQuantity)}<span className="block text-[0.8125rem]">{l.rejectionReason}</span></span> : '0' },
                ]} />,
              },
              { key: 'files', label: 'Files', content: <Attachments owner="GoodsReceipt" id={r.id} empty="Add the signed delivery note or photos of damage." /> },
              { key: 'history', label: 'History', content: <History path={`/goods-receipts/${r.id}/history`} /> },
            ]} />
          </Panel>
          <ConfirmDialog open={dialog === 'post'} onClose={done} title={`Post ${r.reference}?`} action="Post receipt" busy={command.isPending} description="Accepted goods can be billed by the supplier. A posted receipt cannot be edited."
            onConfirm={() => command.mutate({ path: `/goods-receipts/${r.id}/post`, body: { rowVersion: r.rowVersion } })} />
          <ConfirmDialog open={dialog === 'reverse'} onClose={done} title={`Reverse ${r.reference}?`} action="Reverse receipt" danger reason="required" minimum={5} busy={command.isPending}
            description="The accepted quantities go back to the order. This is refused if the goods were already billed." onConfirm={(reason) => command.mutate({ path: `/goods-receipts/${r.id}/reverse`, body: { rowVersion: r.rowVersion, reason } })} />
        </>
      )}
    </QueryView>
  )
}
