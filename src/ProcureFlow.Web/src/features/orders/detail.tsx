import { Download } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link, useParams } from 'react-router-dom'
import { download } from '@/api/client'
import { useCommand, useGet } from '@/api/hooks'
import type { OrderDto, OrderVersionDto } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Button, ButtonLink } from '@/components/button'
import { DataTable } from '@/components/data-table'
import { ConfirmDialog } from '@/components/dialog'
import { Checkbox } from '@/components/field'
import { ItemTable } from '@/components/item-table'
import { Facts, Notice, PageHeader, Panel, Totals } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { Tabs } from '@/components/tabs'
import { approvalEntries, ApprovalRounds, History, Timeline, type TimelineEntry } from '@/components/timeline'
import { useToast } from '@/components/toast'
import { orderTrail, Trail } from '@/components/trail'
import { formatDate, formatDateTime, formatMoney, formatQuantity } from '@/lib/format'
import { AmendDialog, EditOrderDialog } from './dialogs'

function progress(o: OrderDto): TimelineEntry[] {
  const latest = [...o.approvals].filter((a) => a.documentType === 'PurchaseOrder').sort((a, b) => b.createdAt.localeCompare(a.createdAt))[0]
  const stopped = o.status === 'Cancelled' || o.status === 'Declined'
  const step = (title: string, at: string | null, open: boolean): TimelineEntry => ({ title, state: at ? 'done' : open && !stopped ? 'current' : 'waiting', at })
  const received = o.status === 'Received' || o.status === 'Closed'
  return [
    ...(o.createdBy ? [{ title: 'Order created', state: 'done' as const, by: o.createdBy, at: o.createdAt }] : []),
    ...approvalEntries(latest),
    step('Issued to the supplier', o.issuedAt, o.current.status === 'Approved'),
    step('Acknowledged by the supplier', o.acknowledgedAt, o.status === 'Issued'),
    ...(stopped ? [{ title: o.status === 'Declined' ? 'Declined by the supplier' : 'Cancelled', state: 'stopped' as const, note: o.statusReason }] : [
      { title: 'Goods received', state: received ? 'done' as const : o.status === 'PartiallyReceived' ? 'current' as const : 'waiting' as const, note: o.isShortClosed ? 'Closed short of the full quantity' : null },
      step('Closed', o.closedAt, received),
    ]),
  ]
}

function VersionBody({ version, showProgress }: { version: OrderVersionDto; showProgress: boolean }) {
  return (
    <>
      <ItemTable caption={`Items, version ${version.versionNo}`} lines={version.lines} extra={showProgress ? [
        { header: 'Accepted', align: 'right', cell: (l) => <>{formatQuantity(l.accepted)}{l.rejected > 0 && <span className="block text-[0.8125rem] text-bad">{formatQuantity(l.rejected)} rejected</span>}</> },
        { header: 'Billed', align: 'right', cell: (l) => formatQuantity(l.invoiced) },
      ] : []} />
      <div className="border-t border-line p-4">
        <Totals rows={[['Subtotal', formatMoney(version.subtotal)], ['Tax', formatMoney(version.taxTotal)], ['Shipping', formatMoney(version.shippingAmount)]]} total={formatMoney(version.total)} />
      </div>
    </>
  )
}

type Action = 'submit' | 'issue' | 'acknowledge' | 'decline' | 'cancel' | 'close' | 'shortClose'

export default function OrderDetail() {
  const { id } = useParams()
  const { user, can } = useAuth()
  const toast = useToast()
  const query = useGet<OrderDto>(`/purchase-orders/${id}`)
  const [action, setAction] = useState<Action | null>(null)
  const [form, setForm] = useState<'edit' | 'amend' | null>(null)
  const [reopen, setReopen] = useState(false)
  const [exporting, setExporting] = useState(false)
  const external = !!user!.supplierId
  const done = () => setAction(null)
  const command = useCommand<OrderDto>({ success: 'The order was updated.', onSuccess: done, onError: done })

  const pdf = async (o: OrderDto, version?: number) => {
    setExporting(true)
    await download(`/purchase-orders/${o.id}/pdf`, { version }).catch((e: Error) => toast.error(e.message))
    setExporting(false)
  }

  return (
    <QueryView query={query} what="purchase order" rows={8}>
      {(o) => {
        const v = o.current
        const allowed = o.actions
        const run = (path: string, body: object = {}) => command.mutate({ path: `/purchase-orders/${o.id}/${path}`, body: { rowVersion: o.rowVersion, ...body } })
        const ordered = v.lines.reduce((t, l) => t + l.quantity, 0)
        const accepted = v.lines.reduce((t, l) => t + l.accepted, 0)
        const dialogs: Record<Action, { title: string; text: ReactNode; action: string; danger?: boolean; reason?: 'required'; confirm: (reason: string) => void }> = {
          submit: { title: 'Send this order for approval?', text: 'Finance checks it against the reserved budget.', action: 'Send for approval', confirm: () => run('submit') },
          issue: allowed.issueAmendment
            ? { title: 'Issue the amended order?', text: `The supplier receives version ${o.pendingAmendment?.versionNo} and has to acknowledge it. The budget commitment changes to ${formatMoney(o.pendingAmendment?.total ?? 0)}.`, action: 'Issue amendment', confirm: () => run('issue') }
            : { title: 'Issue this order?', text: `${v.supplierName} is notified and ${formatMoney(v.total)} becomes committed spend.`, action: 'Issue order', confirm: () => run('issue') },
          acknowledge: { title: 'Acknowledge this order?', text: `You confirm that you will deliver by ${formatDate(v.expectedDeliveryDate)}.`, action: 'Acknowledge', confirm: () => run('acknowledge') },
          decline: { title: 'Decline this order?', text: 'The buyer sees your reason and may amend or cancel the order.', action: 'Decline order', danger: true, reason: 'required', confirm: (reason) => run('decline', { reason }) },
          cancel: { title: `Cancel ${o.reference}?`, text: reopen ? 'The budget goes back to reserved so another quotation can be awarded.' : 'The budget held for this order is released.', action: 'Cancel order', danger: true, reason: 'required', confirm: (reason) => run('cancel', { reason, reopenSourcing: reopen }) },
          close: { title: 'Close this order?', text: 'Everything was received, billed and paid. No more receipts or invoices can be added.', action: 'Close order', confirm: () => run('close', { shortClose: false, reason: null }) },
          shortClose: { title: 'Close the order short?', text: `${formatQuantity(ordered - accepted)} of ${formatQuantity(ordered)} units were never accepted. The unused budget is released.`, action: 'Close short', danger: true, reason: 'required', confirm: (reason) => run('close', { shortClose: true, reason }) },
        }
        const dialog = action && dialogs[action]
        const readyLabel = o.status === 'PendingApproval' && v.status === 'Approved' ? 'Approved, ready to issue' : undefined

        return (
          <>
            <PageHeader title={o.title} reference={o.reference} status={<StatusBadge status={o.status} label={readyLabel} />} actions={<>
              {allowed.cancel && <Button variant="quiet" onClick={() => { setReopen(false); setAction('cancel') }}>Cancel order</Button>}
              <Button busy={exporting} icon={<Download aria-hidden className="size-4" />} onClick={() => void pdf(o)}>PDF</Button>
              {allowed.edit && <Button onClick={() => setForm('edit')}>Edit</Button>}
              {allowed.amend && <Button onClick={() => setForm('amend')}>Amend</Button>}
              {allowed.decline && <Button onClick={() => setAction('decline')}>Decline</Button>}
              {allowed.shortClose && <Button onClick={() => setAction('shortClose')}>Close short</Button>}
              {allowed.submit && <Button variant="primary" onClick={() => setAction('submit')}>Submit for approval</Button>}
              {(allowed.issue || allowed.issueAmendment) && <Button variant="primary" onClick={() => setAction('issue')}>{allowed.issueAmendment ? 'Issue amendment' : 'Issue to supplier'}</Button>}
              {allowed.acknowledge && <Button variant="primary" onClick={() => setAction('acknowledge')}>Acknowledge</Button>}
              {allowed.receive && <ButtonLink variant="primary" to={`/receiving/new?orderId=${o.id}`}>Record delivery</ButtonLink>}
              {allowed.invoice && <ButtonLink variant="primary" to={`/invoices/new?orderId=${o.id}`}>Create invoice</ButtonLink>}
              {allowed.close && <Button variant="primary" onClick={() => setAction('close')}>Close order</Button>}
            </>} />

            {o.status === 'Declined' && <Notice tone="bad" title={external ? 'You declined this order' : 'The supplier declined this order'}>{o.statusReason}</Notice>}
            {o.status === 'Cancelled' && <Notice tone="bad" title="This order was cancelled">{o.statusReason}</Notice>}
            {o.status === 'Draft' && o.statusReason && <Notice tone="wait" title="Finance sent this order back">{o.statusReason}</Notice>}
            {o.pendingAmendment && (
              <Notice tone="wait" title={o.pendingAmendment.status === 'Approved' ? `Version ${o.pendingAmendment.versionNo} is approved and ready to issue` : `Version ${o.pendingAmendment.versionNo} is waiting for finance`}>
                {o.pendingAmendment.changeReason} New total {formatMoney(o.pendingAmendment.total)}. Version {v.versionNo} stays in force until then.
              </Notice>
            )}
            {!external && <Trail steps={orderTrail(o)} current={o.id} />}

            <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,1fr)_19rem]">
              <div className="min-w-0 space-y-5">
                <Panel title={v.supplierName} note={`Registration ${v.supplierRegistrationNo}`}>
                  <Facts columns={3} items={[
                    ['Contact', `${v.supplierContact}\n${v.supplierEmail}\n${v.supplierPhone}`], ['Supplier address', v.supplierAddress], ['Deliver to', v.deliveryAddress],
                    ['Delivery due', formatDate(v.expectedDeliveryDate)], ['Payment terms', `${v.paymentTermDays} days`], ['Warranty', v.warrantyMonths ? `${v.warrantyMonths} months` : 'None'],
                    v.terms ? ['Terms', v.terms] : null, ['Order version', String(v.versionNo)], external ? null : ['Department', o.departmentName],
                  ]} />
                </Panel>
                <Panel flush>
                  <Tabs label="Order details" tabs={[
                    { key: 'items', label: 'Items', count: v.lines.length, content: <VersionBody version={v} showProgress={!!o.issuedAt} /> },
                    {
                      key: 'receipts', label: 'Deliveries', count: o.receipts.length, content: o.receipts.length === 0 ? <Empty title="Nothing received yet" /> : <DataTable caption="Deliveries" rows={o.receipts} rowKey={(r) => r.id} columns={[
                        { header: 'Receipt', lead: true, cell: (r) => can('receipts.view') ? <Link className="link num" to={`/receiving/${r.id}`}>{r.reference}</Link> : <span className="num">{r.reference}</span> },
                        { header: 'Received', cell: (r) => formatDate(r.receivedDate) }, { header: 'Accepted', align: 'right', cell: (r) => formatQuantity(r.accepted) },
                        { header: 'Rejected', align: 'right', cell: (r) => formatQuantity(r.rejected) }, { header: 'Status', cell: (r) => <StatusBadge status={r.status} /> },
                      ]} />,
                    },
                    ...(can('invoices.view') ? [{
                      key: 'invoices', label: 'Invoices', count: o.invoices.length, content: o.invoices.length === 0 ? <Empty title="No invoices yet">{external ? 'You can bill goods once the buyer has accepted them.' : undefined}</Empty> : <DataTable caption="Invoices" rows={o.invoices} rowKey={(i) => i.id} columns={[
                        { header: 'Invoice', lead: true, cell: (i: OrderDto['invoices'][number]) => <><Link className="link num" to={`/invoices/${i.id}`}>{i.reference}</Link><span className="block text-[0.8125rem] text-muted">Supplier number {i.supplierInvoiceNo}</span></> },
                        { header: 'Total', align: 'right', cell: (i) => formatMoney(i.total) }, { header: 'Paid', align: 'right', cell: (i) => formatMoney(i.paidAmount) }, { header: 'Status', cell: (i) => <StatusBadge status={i.status} /> },
                      ]} />,
                    }] : []),
                    {
                      key: 'versions', label: 'Versions', count: o.versions.length, content: (
                        <ul className="divide-y divide-line">
                          {o.versions.map((x) => (
                            <li key={x.versionNo}>
                              <details>
                                <summary className="flex flex-wrap items-center gap-x-3 gap-y-1 px-4 py-3 hover:bg-page active:bg-quiet-tint">
                                  <span className="font-medium">Version {x.versionNo}</span><StatusBadge status={x.status} /><span className="num sm:ml-auto">{formatMoney(x.total)}</span>
                                  <span className="w-full text-[0.8125rem] text-muted">{x.issuedAt ? `Issued ${formatDateTime(x.issuedAt)}` : `Created ${formatDateTime(x.createdAt)}`}{x.changeReason && `. ${x.changeReason}`}</span>
                                </summary>
                                <div className="border-t border-line"><VersionBody version={x} showProgress={false} />
                                  {x.issuedAt && <div className="px-4 pb-4"><Button busy={exporting} onClick={() => void pdf(o, x.versionNo)}>Download version {x.versionNo} as PDF</Button></div>}</div>
                              </details>
                            </li>
                          ))}
                        </ul>
                      ),
                    },
                    ...(external ? [] : [
                      { key: 'approvals', label: 'Approvals', content: <ApprovalRounds approvals={o.approvals} /> },
                      { key: 'history', label: 'History', content: <History path={`/purchase-orders/${o.id}/history`} /> },
                    ]),
                  ]} />
                </Panel>
              </div>
              <div className="space-y-5">
                <Panel title="Progress"><Timeline entries={progress(o)} /></Panel>
                {o.issuedAt && (
                  <Panel title="Money">
                    <Totals rows={[['Order total', formatMoney(v.total)], ['Paid', formatMoney(o.paidAmount)]]} totalLabel={o.outstandingCommitment === null ? 'Not paid yet' : 'Still committed'} total={formatMoney(o.outstandingCommitment ?? v.total - o.paidAmount)} />
                  </Panel>
                )}
              </div>
            </div>

            {dialog && (
              <ConfirmDialog open onClose={done} title={dialog.title} action={dialog.action} danger={dialog.danger} reason={dialog.reason} minimum={5} busy={command.isPending} onConfirm={dialog.confirm}>
                <p className="text-quiet">{dialog.text}</p>
                {action === 'cancel' && <Checkbox label="Reopen sourcing" hint="Go back to the quotations and award another supplier." checked={reopen} onChange={(e) => setReopen(e.target.checked)} />}
              </ConfirmDialog>
            )}
            {form === 'edit' && <EditOrderDialog order={o} onClose={() => setForm(null)} />}
            {form === 'amend' && <AmendDialog order={o} onClose={() => setForm(null)} />}
          </>
        )
      }}
    </QueryView>
  )
}
