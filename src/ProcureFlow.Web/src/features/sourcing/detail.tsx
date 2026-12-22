import { useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { useCommand, useGet } from '@/api/hooks'
import type { AwardDto, OrderDto, RfqDto } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Attachments } from '@/components/attachments'
import { Button, ButtonLink } from '@/components/button'
import { DataTable } from '@/components/data-table'
import { ConfirmDialog } from '@/components/dialog'
import { ItemName } from '@/components/item-table'
import { Facts, Notice, PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { Tabs } from '@/components/tabs'
import { approvalEntries, History, Timeline } from '@/components/timeline'
import { Trail } from '@/components/trail'
import { formatDateTime, formatMoney, formatQuantity } from '@/lib/format'
import { Comparison } from './comparison'
import { criteria } from './weights'
import { RfqEditor } from './editor'

function Awards({ awards }: { awards: AwardDto[] }) {
  if (awards.length === 0) return <Empty title="No award proposed yet">Score the quotations, then propose a supplier.</Empty>
  return (
    <ul className="divide-y divide-line">
      {awards.map((a) => (
        <li key={a.id} className="grid gap-4 p-4 md:grid-cols-[1fr_16rem]">
          <div className="min-w-0 space-y-2">
            <p className="flex flex-wrap items-center gap-x-3 gap-y-1"><span className="font-semibold">{a.supplierName}</span><span className="num">{formatMoney(a.amount)}</span><StatusBadge status={a.status} /></p>
            <Facts columns={1} items={[[`Reason given by ${a.createdBy}, ${formatDateTime(a.createdAt)}`, a.reason], a.statusReason ? ['Outcome', a.statusReason] : null]} />
          </div>
          <Timeline entries={a.approvals.flatMap(approvalEntries)} />
        </li>
      ))}
    </ul>
  )
}

export default function RfqDetail() {
  const { id } = useParams()
  const { can } = useAuth()
  const navigate = useNavigate()
  const query = useGet<RfqDto>(`/rfqs/${id}`)
  const [dialog, setDialog] = useState<'close' | 'cancel' | null>(null)
  const done = () => setDialog(null)
  const command = useCommand<RfqDto>({ success: (r) => `${r.reference} was ${r.status === 'Cancelled' ? 'cancelled' : 'closed'}.`, onSuccess: done, onError: done })
  const order = useCommand<OrderDto>({ success: (o) => `${o.reference} was created as a draft.`, onSuccess: (o) => navigate(`/purchase-orders/${o.id}`) })

  return (
    <QueryView query={query} what="RFQ" rows={8}>
      {(r) => {
        const sealed = r.status === 'Open'
        const waiting = r.invitations.filter((i) => i.status === 'Invited').length
        const pending = r.awards.find((a) => a.status === 'PendingApproval')
        const activeOrder = r.order && r.order.status !== 'Cancelled' ? r.order : null
        const compare = r.status === 'Closed' || r.status === 'Evaluated' || r.status === 'Awarded'
        return (
          <>
            <PageHeader title={r.title} reference={r.reference} status={<StatusBadge status={r.status} label={pending ? 'Award in approval' : r.status === 'Closed' ? 'Closed, ready to score' : undefined} />} actions={r.canManage && <>
              {['Draft', 'Open', 'Closed', 'Evaluated'].includes(r.status) && !pending && <Button variant="quiet" onClick={() => setDialog('cancel')}>Cancel RFQ</Button>}
              {sealed && <Button onClick={() => setDialog('close')}>Close now</Button>}
              {r.status === 'Awarded' && !activeOrder && can('orders.manage') && <Button variant="primary" busy={order.isPending} onClick={() => order.mutate({ path: '/purchase-orders', body: { rfqId: r.id, deliveryAddress: null, expectedDeliveryDate: null, terms: null } })}>Create purchase order</Button>}
              {activeOrder && <ButtonLink to={`/purchase-orders/${activeOrder.id}`} variant="primary">Open {activeOrder.reference}</ButtonLink>}
            </>} />
            {r.status === 'Cancelled' && <Notice tone="bad" title="This RFQ was cancelled">{r.statusReason}</Notice>}
            {sealed && <Notice tone="info" title={`${r.invitations.filter((i) => i.status === 'Quoted').length} of ${r.invitations.length} suppliers have quoted`}>Prices stay sealed until {formatDateTime(r.deadline)}, or until you close the RFQ early.</Notice>}
            {pending && <Notice tone="wait" title={`${pending.supplierName} is proposed for ${formatMoney(pending.amount)}`}>The department manager has to approve the award before an order can be created.</Notice>}
            <Trail current={r.id} steps={[
              { stage: 'Request', documents: [{ id: r.requisitionId, reference: r.requisitionReference }] },
              { stage: 'RFQ', documents: [{ id: r.id, reference: r.reference, status: r.status }] },
              { stage: 'Order', documents: r.order ? [r.order] : [] },
            ]} />
            <div className="space-y-5">
              {r.status === 'Draft' && r.canManage && <RfqEditor key={r.id} rfq={r} />}
              {compare && <Comparison key={r.rowVersion} rfq={r} />}
              <Panel flush>
                <Tabs label="RFQ details" tabs={[
                  ...(r.awards.length > 0 ? [{ key: 'awards', label: 'Award', content: <Awards awards={r.awards} /> }] : []),
                  {
                    key: 'overview', label: 'Overview', content: (
                      <div className="p-4"><Facts columns={3} items={[
                        ['Department', r.departmentName], ['Category', r.categoryName], ['Created by', `${r.createdBy}, ${formatDateTime(r.createdAt)}`],
                        ['Deadline', formatDateTime(r.deadline)], ['Budget reserved', formatMoney(r.estimatedTotal)], ['Published', r.publishedAt ? formatDateTime(r.publishedAt) : 'Not yet'],
                        ['Scoring', criteria.map(([key, label]) => `${label} ${r.weights[key]}%`).join(', ')], ['Terms', r.terms || 'None'], r.statusReason && r.status !== 'Cancelled' ? ['Reason for closing', r.statusReason] : null,
                      ]} /></div>
                    ),
                  },
                  {
                    key: 'items', label: 'Items', count: r.lines.length, content: <DataTable caption="Items" rows={r.lines} rowKey={(l) => l.id} columns={[
                      { header: 'Item', lead: true, cell: (l) => <ItemName {...l} /> },
                      { header: 'Quantity', align: 'right', cell: (l) => `${formatQuantity(l.quantity)} ${l.unitCode}` },
                    ]} />,
                  },
                  {
                    key: 'suppliers', label: 'Suppliers', count: r.invitations.length, content: r.invitations.length === 0 ? <Empty title="No suppliers selected yet" /> : <DataTable caption="Invited suppliers" rows={r.invitations} rowKey={(i) => i.supplierId} columns={[
                      { header: 'Supplier', lead: true, cell: (i) => i.supplierName },
                      { header: 'Invited', cell: (i) => (i.invitedAt ? formatDateTime(i.invitedAt) : 'When published') },
                      { header: 'Responded', cell: (i) => (i.respondedAt ? formatDateTime(i.respondedAt) : 'Not yet') },
                      { header: 'Response', cell: (i) => <StatusBadge status={i.status} label={i.status === 'Pending' ? 'Not sent' : i.status === 'Invited' ? 'No reply yet' : undefined} /> },
                    ]} />,
                  },
                  { key: 'documents', label: 'Files', content: <Attachments owner="Rfq" id={r.id} empty="Add drawings or specifications here before publishing. Invited suppliers can open them." /> },
                  { key: 'history', label: 'History', content: <History path={`/rfqs/${r.id}/history`} /> },
                ]} />
              </Panel>
            </div>
            <ConfirmDialog open={dialog === 'close'} onClose={done} title="Close this RFQ now?" action="Close RFQ" busy={command.isPending} reason={waiting > 0 ? 'required' : 'optional'} reasonLabel="Reason for closing early"
              description={waiting > 0 ? `${waiting} supplier${waiting === 1 ? ' has' : 's have'} not replied yet and will no longer be able to quote.` : 'Every supplier has replied. Prices are revealed once it closes.'}
              onConfirm={(reason) => command.mutate({ path: `/rfqs/${r.id}/close`, body: { rowVersion: r.rowVersion, reason: reason || null } })} />
            <ConfirmDialog open={dialog === 'cancel'} onClose={done} title={`Cancel ${r.reference}?`} action="Cancel RFQ" danger busy={command.isPending} reason="required" minimum={5}
              description="Invited suppliers are told. The purchase request stays approved, so you can start a new RFQ for it."
              onConfirm={(reason) => command.mutate({ path: `/rfqs/${r.id}/cancel`, body: { rowVersion: r.rowVersion, reason } })} />
          </>
        )
      }}
    </QueryView>
  )
}
