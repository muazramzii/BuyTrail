import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { useCommand, useGet } from '@/api/hooks'
import type { BillingProposal, InvoiceDto, SaveInvoiceRequest } from '@/api/types'
import { Button, ButtonLink } from '@/components/button'
import { ConfirmDialog } from '@/components/dialog'
import { Field, FormError } from '@/components/field'
import { ItemName } from '@/components/item-table'
import { Notice, PageHeader, Panel } from '@/components/page'
import { QueryView } from '@/components/states'
import { useToast } from '@/components/toast'
import { OrderPicker } from '@/features/receiving/list'
import { formatMoney, formatQuantity, today } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'
import { lineNet, totals } from '@/lib/money'

interface Values { supplierInvoiceNo: string; invoiceDate: string; shippingAmount: number; roundingAdjustment: number; lines: Array<{ quantity: number; unitPrice: number; taxRate: number }> }

function InvoiceEditor({ proposal, saved }: { proposal: BillingProposal; saved?: InvoiceDto }) {
  const navigate = useNavigate()
  const toast = useToast()
  const [failure, setFailure] = useState('')
  const [confirming, setConfirming] = useState(false)
  const { register, control, handleSubmit, setError, formState: { errors } } = useForm<Values>({
    defaultValues: {
      supplierInvoiceNo: saved?.supplierInvoiceNo ?? '', invoiceDate: saved?.invoiceDate ?? today(),
      shippingAmount: saved?.shippingAmount ?? proposal.shippingRemaining, roundingAdjustment: saved?.roundingAdjustment ?? proposal.roundingAdjustment,
      lines: proposal.lines.map((l) => {
        const line = saved?.lines.find((x) => x.lineNo === l.lineNo)
        return { quantity: line?.quantity ?? (saved ? 0 : l.billable), unitPrice: line?.unitPrice ?? l.unitPrice, taxRate: line?.taxRate ?? l.taxRate }
      }),
    },
  })
  const values = useWatch({ control })
  const rows = proposal.lines.map((_, i) => ({ quantity: values.lines?.[i]?.quantity || 0, unitPrice: values.lines?.[i]?.unitPrice || 0, taxRate: values.lines?.[i]?.taxRate || 0 }))
  const figures = totals(rows, values.shippingAmount, values.roundingAdjustment)
  const showRounding = proposal.roundingAdjustment !== 0 || (saved?.roundingAdjustment ?? 0) !== 0

  const save = useCommand<InvoiceDto>({ onError: (e) => { setConfirming(false); setFailure(placeErrors(e, setError, ['supplierInvoiceNo', 'invoiceDate', 'shippingAmount', 'roundingAdjustment'])); return true } })
  const submit = useCommand<InvoiceDto>({ success: (i) => `${i.reference} was submitted.` })
  const busy = save.isPending || submit.isPending

  const store = (v: Values) => {
    setFailure('')
    const body: SaveInvoiceRequest = {
      ...v, purchaseOrderId: proposal.purchaseOrderId, rowVersion: saved?.rowVersion ?? null,
      lines: v.lines.map((l, i) => ({ ...l, lineNo: proposal.lines[i]!.lineNo })).filter((l) => l.quantity > 0),
    }
    return save.mutateAsync({ path: saved ? `/invoices/${saved.id}` : '/invoices', method: saved ? 'PUT' : 'POST', body }).catch(() => null)
  }
  const checked = (next: (values: Values) => void) => handleSubmit((v) => {
    if (!v.lines.some((l) => l.quantity > 0)) { setFailure('Bill at least one item.'); return }
    next(v)
  })
  const saveDraft = checked(async (v) => {
    const result = await store(v)
    if (!result) return
    toast.success(`${result.reference} was saved as a draft.`)
    navigate(`/invoices/${result.id}`)
  })
  const send = handleSubmit(async (v) => {
    const result = await store(v)
    if (!result) return
    await submit.mutateAsync({ path: `/invoices/${result.id}/submit`, body: { rowVersion: result.rowVersion } }).catch(() => null)
    navigate(`/invoices/${result.id}`)
  })
  const positive = (v: number) => v >= 0 || 'Enter zero or more.'

  return (
    <>
      <PageHeader title={saved ? `Edit ${saved.reference}` : 'New invoice'} reference={proposal.orderReference}>{proposal.title}</PageHeader>
      {saved?.status === 'CorrectionRequired' && <Notice tone="wait" title="The buyer asked for a correction">{saved.statusReason}</Notice>}
      <form noValidate onSubmit={(e) => e.preventDefault()} className="space-y-5">
        <FormError message={failure} />
        <Panel title="Invoice">
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <Field label="Your invoice number" hint="Each number can be used once." error={errors.supplierInvoiceNo?.message}>{(c) => <input {...c} maxLength={60} {...register('supplierInvoiceNo', { validate: (v) => /[\p{L}\p{N}]/u.test(v) || 'Enter your invoice number.' })} />}</Field>
            <Field label="Invoice date" error={errors.invoiceDate?.message}>{(c) => <input {...c} type="date" max={today()} {...register('invoiceDate', { validate: (v) => (!v ? 'Set the date.' : v <= today() || 'The date cannot be in the future.') })} />}</Field>
            <Field label="Shipping (RM)" hint={`${formatMoney(proposal.shippingRemaining)} left to bill`} error={errors.shippingAmount?.message}>{(c) => <input {...c} type="number" inputMode="decimal" min={0} step="any" {...register('shippingAmount', { valueAsNumber: true, validate: positive })} />}</Field>
            {showRounding && <Field label="Rounding (RM)" hint="Keeps the last invoice within the order total." error={errors.roundingAdjustment?.message}>{(c) => <input {...c} type="number" inputMode="decimal" min={-0.99} max={0} step="0.01" {...register('roundingAdjustment', { valueAsNumber: true, validate: (v) => (v > -1 && v <= 0) || 'Between -0.99 and 0.' })} />}</Field>}
          </div>
        </Panel>
        <Panel title="Items" note="Quantities start at what was accepted and not billed yet. A mismatch with the order goes to finance for review." flush>
          <div className="md:overflow-x-auto">
            <table role="table" className="grid-table stacks">
              <caption className="sr-only">Billed items</caption>
              <thead role="rowgroup"><tr role="row">
                <th role="columnheader" scope="col">Item</th><th role="columnheader" scope="col" className="right">Ready to bill</th><th role="columnheader" scope="col">Quantity</th>
                <th role="columnheader" scope="col">Unit price (RM)</th><th role="columnheader" scope="col">Tax %</th><th role="columnheader" scope="col" className="right">Net amount</th>
              </tr></thead>
              <tbody role="rowgroup">
                {proposal.lines.map((l, i) => {
                  const row = errors.lines?.[i]
                  const input = (name: 'quantity' | 'unitPrice' | 'taxRate', label: string, check: (v: number) => true | string) => (
                    <Field label={`${label}, item ${l.lineNo}`} hideLabel error={row?.[name]?.message}>
                      {(c) => <input {...c} type="number" inputMode="decimal" min={0} step="any" {...register(`lines.${i}.${name}`, { valueAsNumber: true, validate: check })} />}
                    </Field>
                  )
                  return (
                    <tr key={l.lineNo} role="row">
                      <td role="cell" data-label="Item" className="lead"><ItemName lineNo={l.lineNo} description={l.description} /></td>
                      <td role="cell" data-label="Ready to bill" className="right"><div>{formatQuantity(l.billable)} {l.unitCode}<span className="block text-[0.8125rem] text-muted">{formatQuantity(l.accepted)} accepted, {formatQuantity(l.billed)} billed</span></div></td>
                      <td role="cell" data-label="Quantity" className="stretch md:w-28">{input('quantity', 'Quantity', positive)}</td>
                      <td role="cell" data-label="Unit price (RM)" className="stretch md:w-32">{input('unitPrice', 'Unit price', positive)}</td>
                      <td role="cell" data-label="Tax %" className="stretch md:w-24">{input('taxRate', 'Tax percent', (v) => (v >= 0 && v <= 100) || 'Between 0 and 100.')}</td>
                      <td role="cell" data-label="Net amount" className="right md:pt-4.5">{formatMoney(lineNet(rows[i]!))}</td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        </Panel>
        <div data-action-bar className="panel sticky bottom-0 z-10 -mx-3 flex flex-wrap items-center justify-between gap-x-6 gap-y-3 rounded-none border-x-0 px-4 py-3 md:mx-0 md:rounded-panel md:border-x">
          <dl className="num flex flex-wrap gap-x-6 gap-y-1">
            <div className="hidden sm:block"><dt className="text-[0.8125rem] text-muted">Subtotal</dt><dd>{formatMoney(figures.subtotal)}</dd></div>
            <div className="hidden sm:block"><dt className="text-[0.8125rem] text-muted">Tax</dt><dd>{formatMoney(figures.tax)}</dd></div>
            <div><dt className="text-[0.8125rem] text-muted">Total</dt><dd className="font-semibold">{formatMoney(figures.total)}</dd></div>
            <div><dt className="text-[0.8125rem] text-muted">Left on the order</dt><dd>{formatMoney(proposal.commitmentRemaining)}</dd></div>
          </dl>
          <div className="flex flex-wrap gap-2">
            <ButtonLink to={saved ? `/invoices/${saved.id}` : `/purchase-orders/${proposal.purchaseOrderId}`} variant="quiet">Cancel</ButtonLink>
            <Button busy={save.isPending && !confirming} disabled={busy} onClick={() => void saveDraft()}>Save draft</Button>
            <Button variant="primary" disabled={busy} onClick={() => void checked(() => { setFailure(''); setConfirming(true) })()}>Submit invoice</Button>
          </div>
        </div>
      </form>
      <ConfirmDialog open={confirming} onClose={() => setConfirming(false)} title="Submit this invoice?" action="Submit invoice" busy={busy} onConfirm={() => void send()}
        description={`${formatMoney(figures.total)} against ${proposal.orderReference}. It is compared with the order and the accepted goods as soon as you submit.`} />
    </>
  )
}

export default function InvoiceForm() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const saved = useGet<InvoiceDto>(id ? `/invoices/${id}` : null)
  const orderId = saved.data?.purchaseOrderId ?? params.get('orderId')
  const proposal = useGet<BillingProposal>(orderId ? '/invoices/proposal' : null, { purchaseOrderId: orderId })
  if (!id && !orderId) return <OrderPicker title="New invoice" action="Bill this order" status="PartiallyReceived,Received" to={(o) => `/invoices/new?orderId=${o}`} empty="No orders are ready to bill" />
  if (id && !saved.data) return <QueryView query={saved} what="invoice" rows={6}>{() => null}</QueryView>
  if (saved.data && !saved.data.canEdit) return <Navigate to={`/invoices/${id}`} replace />
  return (
    <QueryView query={proposal} what="order" rows={6}>
      {(p) => !id && !p.lines.some((l) => l.billable > 0) ? (
        <><PageHeader title="New invoice" reference={p.orderReference} /><Notice tone="info" title="Nothing is ready to bill on this order" actions={<ButtonLink to={`/purchase-orders/${p.purchaseOrderId}`}>Back to the order</ButtonLink>}>Everything accepted so far is already on an invoice.</Notice></>
      ) : <InvoiceEditor proposal={p} saved={saved.data} />}
    </QueryView>
  )
}
