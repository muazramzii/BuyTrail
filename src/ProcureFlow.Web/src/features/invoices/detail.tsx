import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { Link, useParams } from 'react-router-dom'
import { useCommand, useGet } from '@/api/hooks'
import type { InvoiceDto, RecordPaymentRequest } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Attachments } from '@/components/attachments'
import { Button, ButtonLink } from '@/components/button'
import { DataTable } from '@/components/data-table'
import { ConfirmDialog, Dialog } from '@/components/dialog'
import { Field, FormError } from '@/components/field'
import { Facts, Notice, PageHeader, Panel, Totals } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { Tabs } from '@/components/tabs'
import { ApprovalRounds, History } from '@/components/timeline'
import { OrderTrail } from '@/components/trail'
import { formatDate, formatDateTime, formatMoney, today } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'
import { ThreeWayMatch } from './match'

function PaymentDialog({ invoice, onClose }: { invoice: InvoiceDto; onClose: () => void }) {
  const [failure, setFailure] = useState('')
  const { register, handleSubmit, setError, formState: { errors } } = useForm<{ amount: number; paidOn: string; method: string; externalReference: string; notes: string }>({
    defaultValues: { amount: invoice.outstandingAmount, paidOn: today(), method: 'Bank transfer', externalReference: '', notes: '' },
  })
  const record = useCommand<InvoiceDto>({
    success: (i) => (i.status === 'Paid' ? `${i.reference} is paid in full.` : `The payment was recorded. ${formatMoney(i.outstandingAmount)} is still unpaid.`), onSuccess: onClose,
    onError: (e) => { setFailure(placeErrors(e, setError, ['amount', 'paidOn', 'method', 'externalReference', 'notes'])); return true },
  })
  const submit = handleSubmit((v) => {
    setFailure('')
    const body: RecordPaymentRequest = { ...v, notes: v.notes.trim() || null, rowVersion: invoice.rowVersion }
    record.mutate({ path: `/payments/${invoice.id}/record`, body })
  })
  return (
    <Dialog open onClose={onClose} title={`Record a payment to ${invoice.supplierName}`} description="This records a payment you already made. ProcureFlow does not move any money.">
      <form noValidate onSubmit={(e) => void submit(e)} className="space-y-4">
        <FormError message={failure} />
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Amount (RM)" hint={`${formatMoney(invoice.outstandingAmount)} unpaid`} error={errors.amount?.message}>
            {(c) => <input {...c} type="number" inputMode="decimal" min={0} step="0.01" {...register('amount', { valueAsNumber: true, validate: (v) => (!(v > 0) ? 'Enter an amount above zero.' : v <= invoice.outstandingAmount || 'More than what is unpaid.') })} />}
          </Field>
          <Field label="Paid on" error={errors.paidOn?.message}>{(c) => <input {...c} type="date" max={today()} {...register('paidOn', { validate: (v) => (!v ? 'Set the date.' : v <= today() || 'The date cannot be in the future.') })} />}</Field>
          <Field label="Method" error={errors.method?.message}>{(c) => <select {...c} {...register('method')}>{['Bank transfer', 'Cheque', 'Card', 'Cash'].map((m) => <option key={m}>{m}</option>)}</select>}</Field>
          <Field label="Bank or cheque reference" error={errors.externalReference?.message}>{(c) => <input {...c} maxLength={100} {...register('externalReference', { validate: (v) => !!v.trim() || 'Enter the reference from the payment.' })} />}</Field>
          <Field label="Notes" optional error={errors.notes?.message} className="sm:col-span-2">{(c) => <textarea {...c} rows={2} maxLength={1000} {...register('notes')} />}</Field>
        </div>
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end"><Button onClick={onClose}>Go back</Button><Button type="submit" variant="primary" busy={record.isPending}>Record payment</Button></div>
      </form>
    </Dialog>
  )
}

type Action = 'submit' | 'AcceptVariance' | 'RequestCorrection' | 'Reject'

export default function InvoiceDetail() {
  const { id } = useParams()
  const { user, can } = useAuth()
  const query = useGet<InvoiceDto>(`/invoices/${id}`)
  const [action, setAction] = useState<Action | null>(null)
  const [paying, setPaying] = useState(false)
  const external = !!user!.supplierId
  const done = () => setAction(null)
  const command = useCommand<InvoiceDto>({ success: 'The invoice was updated.', onSuccess: done, onError: done })

  return (
    <QueryView query={query} what="invoice" rows={8}>
      {(i) => {
        const resolve = (resolution: Action) => (reason: string) => command.mutate({ path: `/invoices/${i.id}/resolve-exception`, body: { resolution, reason, rowVersion: i.rowVersion } })
        const dialogs = {
          submit: { title: `Submit ${i.reference}?`, text: 'It is compared with the order and the accepted goods as soon as you submit.', action: 'Submit invoice', minimum: 0, confirm: () => command.mutate({ path: `/invoices/${i.id}/submit`, body: { rowVersion: i.rowVersion } }) },
          AcceptVariance: { title: 'Accept the difference?', text: 'The invoice goes on to payment approval. Your reason is kept in the audit trail and shown to the payment approver.', action: 'Accept difference', minimum: 10, confirm: resolve('AcceptVariance') },
          RequestCorrection: { title: 'Ask the supplier to correct it?', text: `${i.supplierName} reads your message and can resubmit the invoice.`, action: 'Send back', minimum: 5, confirm: resolve('RequestCorrection') },
          Reject: { title: `Reject ${i.reference}?`, text: 'The invoice is closed for good. The supplier has to bill the goods on a new invoice.', action: 'Reject invoice', minimum: 5, confirm: resolve('Reject') },
        } satisfies Record<Action, object>
        const dialog = action && dialogs[action]
        const overdue = i.dueDate && i.outstandingAmount > 0 && i.dueDate < today() && i.status !== 'Rejected' && i.status !== 'Draft'
        return (
          <>
            <PageHeader title={i.orderTitle} reference={i.reference} status={<StatusBadge status={i.status} />} actions={<>
              {i.canResolve && <Button variant="quiet" className="text-bad!" onClick={() => setAction('Reject')}>Reject</Button>}
              {i.canMatch && <Button busy={command.isPending && !action} onClick={() => command.mutate({ path: `/invoices/${i.id}/match`, body: { rowVersion: i.rowVersion } })}>Match again</Button>}
              {i.canResolve && i.status === 'Exception' && <Button variant={i.canAcceptVariance ? 'secondary' : 'primary'} onClick={() => setAction('RequestCorrection')}>Ask for a correction</Button>}
              {i.canAcceptVariance && <Button variant="primary" onClick={() => setAction('AcceptVariance')}>Accept difference</Button>}
              {i.canEdit && <ButtonLink to={`/invoices/${i.id}/edit`}>Edit</ButtonLink>}
              {i.canEdit && i.status === 'Draft' && <Button variant="primary" onClick={() => setAction('submit')}>Submit invoice</Button>}
              {i.canRecordPayment && <Button variant="primary" onClick={() => setPaying(true)}>Record payment</Button>}
            </>} />
            {i.status === 'Exception' && <Notice tone="bad" title={external ? 'The buyer is reviewing a difference on this invoice' : i.canAcceptVariance || !can('invoices.review') ? 'This invoice does not match' : 'This difference cannot be accepted'}>
              {i.statusReason ?? 'See the result for each item below.'}{can('invoices.review') && !i.canAcceptVariance && ' Quantities and totals must agree with the accepted goods and the order, so ask for a correction or match again after the order changes.'}
            </Notice>}
            {i.status === 'CorrectionRequired' && <Notice tone="wait" title={external ? 'The buyer asked for a correction' : 'Waiting for the supplier to correct this invoice'}>{i.statusReason}</Notice>}
            {i.status === 'Rejected' && <Notice tone="bad" title="This invoice was rejected">{i.statusReason}</Notice>}
            {i.status === 'PendingPaymentApproval' && can('approvals.decide') && <Notice tone="wait" title="Payment needs approval" actions={<ButtonLink to="/approvals">Open approvals</ButtonLink>}>Whoever approves the payment cannot also record it.</Notice>}
            {i.varianceAcceptedReason && <Notice tone="info" title={`Difference accepted by ${i.varianceAcceptedBy}`}>{i.varianceAcceptedReason}</Notice>}
            {!external && <OrderTrail orderId={i.purchaseOrderId} current={i.id} />}
            <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,1fr)_19rem]">
              <div className="min-w-0 space-y-5">
                <Panel title="Three-way match" note={i.matchRunNo === 0 ? 'Order, accepted goods and invoice are compared when the invoice is submitted.' : i.matchRunNo === 1 ? undefined : `Checked ${i.matchRunNo} times. The latest result is shown.`} flush><ThreeWayMatch invoice={i} /></Panel>
                <Panel flush>
                  <Tabs label="Invoice details" tabs={[
                    {
                      key: 'payments', label: 'Payments', count: i.payments.length, content: i.payments.length === 0 ? <Empty title="No payments recorded" /> : <DataTable caption="Payments" rows={i.payments} rowKey={(p) => p.id} columns={[
                        { header: 'Payment', lead: true, cell: (p) => <><span className="num font-medium">{p.reference}</span>{p.notes && <span className="block text-[0.8125rem] text-muted">{p.notes}</span>}</> },
                        { header: 'Paid on', cell: (p) => formatDate(p.paidOn) }, { header: 'Method', cell: (p) => <>{p.method}<span className="block text-[0.8125rem] text-muted">{p.externalReference}</span></> },
                        ...(external ? [] : [{ header: 'Recorded by', cell: (p: InvoiceDto['payments'][number]) => p.recordedBy }]), { header: 'Amount', align: 'right' as const, cell: (p: InvoiceDto['payments'][number]) => formatMoney(p.amount) },
                      ]} />,
                    },
                    { key: 'files', label: 'Files', content: <Attachments owner="Invoice" id={i.id} empty="No copy of the invoice was attached." /> },
                    ...(external ? [] : [
                      { key: 'approvals', label: 'Approvals', count: i.approvals.length, content: <ApprovalRounds approvals={i.approvals} /> },
                      { key: 'history', label: 'History', content: <History path={`/invoices/${i.id}/history`} /> },
                    ]),
                  ]} />
                </Panel>
              </div>
              <div className="space-y-5">
                <Panel title="Amounts">
                  <Totals rows={[
                    ['Subtotal', formatMoney(i.subtotal)], ['Tax', formatMoney(i.taxTotal)], ['Shipping', formatMoney(i.shippingAmount)],
                    ...(i.roundingAdjustment !== 0 ? [['Rounding', formatMoney(i.roundingAdjustment)] as [string, string]] : []), ['Invoice total', formatMoney(i.total)], ['Paid', formatMoney(i.paidAmount)],
                  ]} totalLabel="Unpaid" total={formatMoney(i.outstandingAmount)} />
                </Panel>
                <Panel title="Invoice">
                  <Facts columns={1} items={[
                    ['Supplier', i.supplierName], ['Supplier invoice number', i.supplierInvoiceNo], ['Order', <Link className="link num" to={`/purchase-orders/${i.purchaseOrderId}`}>{i.orderReference}</Link>],
                    ['Invoice date', formatDate(i.invoiceDate)], ['Due', i.dueDate ? <>{formatDate(i.dueDate)}{overdue && <span className="block font-medium text-bad">Overdue</span>}</> : 'Not set'],
                    ['Submitted', i.submittedAt ? formatDateTime(i.submittedAt) : 'Not yet'], i.paymentApprovedBy ? ['Payment approved', `${i.paymentApprovedBy}, ${formatDateTime(i.paymentApprovedAt)}`] : null,
                  ]} />
                </Panel>
              </div>
            </div>
            {dialog && <ConfirmDialog open onClose={done} title={dialog.title} action={dialog.action} danger={action === 'Reject'} reason={action === 'submit' ? undefined : 'required'} minimum={dialog.minimum} description={dialog.text} busy={command.isPending} onConfirm={dialog.confirm} />}
            {paying && <PaymentDialog invoice={i} onClose={() => setPaying(false)} />}
          </>
        )
      }}
    </QueryView>
  )
}
