import { useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { useCommand, useGet } from '@/api/hooks'
import type { RequisitionDto, RfqDto } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Attachments } from '@/components/attachments'
import { Button, ButtonLink } from '@/components/button'
import { ConfirmDialog } from '@/components/dialog'
import { ItemTable } from '@/components/item-table'
import { Facts, Notice, PageHeader, Panel, Totals } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { Tabs } from '@/components/tabs'
import { ApprovalRounds, approvalEntries, History, Timeline, type TimelineEntry } from '@/components/timeline'
import { Trail, type TrailStep } from '@/components/trail'
import { formatDate, formatDateTime, formatMoney } from '@/lib/format'

const trail = (r: RequisitionDto): TrailStep[] => {
  const of = (type: string) => r.documents.filter((d) => d.type === type)
  return [
    { stage: 'Request', documents: [{ id: r.id, reference: r.reference, status: r.status }] },
    { stage: 'RFQ', documents: of('Rfq') },
    { stage: 'Order', documents: of('PurchaseOrder') },
  ]
}

function workflow(r: RequisitionDto): TimelineEntry[] {
  const latest = [...r.approvals].sort((a, b) => b.createdAt.localeCompare(a.createdAt))[0]
  const entries: TimelineEntry[] = [{ title: 'Request created', state: 'done', by: r.requesterName, at: r.createdAt }]
  if (r.submittedAt) entries.push({ title: r.revisionNo > 1 ? `Submitted (revision ${r.revisionNo})` : 'Submitted', state: 'done', by: r.requesterName, at: r.submittedAt })
  else if (r.status === 'Draft') entries.push({ title: 'Submit for approval', state: 'current' })
  entries.push(...approvalEntries(latest))
  if (r.status === 'RevisionRequired') entries.push({ title: 'Revise and resubmit', state: 'current', by: r.requesterName })
  if (r.status === 'Cancelled') entries.push({ title: 'Cancelled', state: 'stopped', note: r.statusReason })
  if (r.approvedAt) entries.push({ title: 'Budget reserved', state: 'done', at: r.approvedAt, note: r.reservedAmount > 0 ? `${formatMoney(r.reservedAmount)} held` : null })
  else if (latest?.status === 'Pending') entries.push({ title: 'Budget reserved', state: 'waiting' })
  return entries
}

export default function RequisitionDetail() {
  const { id } = useParams()
  const { can } = useAuth()
  const navigate = useNavigate()
  const query = useGet<RequisitionDto>(`/requisitions/${id}`)
  const [dialog, setDialog] = useState<'submit' | 'cancel' | null>(null)
  const close = () => setDialog(null)
  const command = useCommand<RequisitionDto>({ success: (r) => (r.status === 'Cancelled' ? `${r.reference} was cancelled.` : `${r.reference} was sent for approval.`), onSuccess: close, onError: close })
  const source = useCommand<RfqDto>({ success: (r) => `${r.reference} was created.`, onSuccess: (r) => navigate(`/rfqs/${r.id}`) })

  return (
    <QueryView query={query} what="request" rows={8}>
      {(r) => (
        <>
          <PageHeader title={r.title} reference={r.reference} status={<StatusBadge status={r.status} />} actions={<>
            {r.canCancel && <Button variant="quiet" onClick={() => setDialog('cancel')}>{r.status === 'Approved' ? 'Cancel request' : 'Withdraw request'}</Button>}
            {r.canEdit && <ButtonLink to={`/requisitions/${r.id}/edit`}>Edit</ButtonLink>}
            {r.canSubmit && <Button variant="primary" onClick={() => setDialog('submit')}>{r.status === 'RevisionRequired' ? 'Resubmit' : 'Submit for approval'}</Button>}
            {r.canSource && can('rfqs.manage') && <Button variant="primary" busy={source.isPending} onClick={() => source.mutate({ path: '/rfqs', body: { requisitionId: r.id } })}>Start RFQ</Button>}
          </>} />
          {r.status === 'RevisionRequired' && <Notice tone="wait" title="Changes were requested">{r.statusReason}</Notice>}
          {r.status === 'Rejected' && <Notice tone="bad" title="This request was rejected">{r.statusReason}</Notice>}
          <Trail steps={trail(r)} current={r.id} />
          <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,1fr)_19rem]">
            <div className="min-w-0 space-y-5">
              <Panel>
                <Facts columns={3} items={[
                  ['Requester', r.requesterName], ['Department', r.departmentName], ['Cost centre', r.costCentreName],
                  ['Budget category', r.categoryName], ['Needed by', formatDate(r.requiredDate)], ['Revision', r.revisionNo],
                ]} />
                <div className="mt-4 border-t border-line pt-3">
                  <Facts columns={1} items={[['Why it is needed', <span className="block max-w-prose">{r.justification}</span>]]} />
                </div>
              </Panel>
              <Panel flush>
                <Tabs label="Request details" tabs={[
                  {
                    key: 'items', label: 'Items', count: r.lines.length, content: <>
                      <ItemTable caption="Requested items" lines={r.lines} />
                      <div className="border-t border-line p-4"><Totals rows={[['Subtotal', formatMoney(r.subtotal)], ['Tax', formatMoney(r.taxTotal)]]} total={formatMoney(r.total)} /></div>
                    </>,
                  },
                  { key: 'approvals', label: 'Approvals', count: r.approvals.length, content: <ApprovalRounds approvals={r.approvals} /> },
                  { key: 'documents', label: 'Files', content: <Attachments owner="Requisition" id={r.id} empty="The requester did not add any files." /> },
                  {
                    key: 'revisions', label: 'Submitted versions', count: r.snapshots.length, content: r.snapshots.length === 0 ? <Empty title="Not submitted yet">Each submission is kept exactly as the approvers saw it.</Empty> : (
                      <ul className="divide-y divide-line">
                        {r.snapshots.map((s) => <li key={s.revisionNo} className="flex justify-between gap-4 px-4 py-2.5"><span>Revision {s.revisionNo}, submitted {formatDateTime(s.submittedAt)}</span><span className="num">{formatMoney(s.total)}</span></li>)}
                      </ul>
                    ),
                  },
                  { key: 'history', label: 'History', content: <History path={`/requisitions/${r.id}/history`} /> },
                ]} />
              </Panel>
            </div>
            <Panel title="Progress"><Timeline entries={workflow(r)} /></Panel>
          </div>
          <ConfirmDialog open={dialog === 'submit'} onClose={close} title="Send this request for approval?" action="Send for approval" busy={command.isPending}
            description={`The request totals ${formatMoney(r.total)}. You cannot edit it while your manager and finance are deciding.`}
            onConfirm={() => command.mutate({ path: `/requisitions/${r.id}/submit`, body: { rowVersion: r.rowVersion } })} />
          <ConfirmDialog open={dialog === 'cancel'} onClose={close} title={`Cancel ${r.reference}?`} action="Cancel request" danger reason="required" minimum={5} busy={command.isPending}
            description={r.reservedAmount > 0 ? `This releases ${formatMoney(r.reservedAmount)} back to the budget and cannot be undone.` : 'This cannot be undone.'}
            onConfirm={(reason) => command.mutate({ path: `/requisitions/${r.id}/cancel`, body: { rowVersion: r.rowVersion, reason } })} />
        </>
      )}
    </QueryView>
  )
}
