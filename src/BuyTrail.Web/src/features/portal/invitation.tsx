import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { useParams } from 'react-router-dom'
import { useCommand, useGet } from '@/api/hooks'
import type { PortalInvitation, SubmitQuoteRequest } from '@/api/types'
import { Attachments } from '@/components/attachments'
import { Button, ButtonLink } from '@/components/button'
import { DataTable } from '@/components/data-table'
import { ConfirmDialog } from '@/components/dialog'
import { Field, FormError } from '@/components/field'
import { ItemName } from '@/components/item-table'
import { Facts, Notice, PageHeader, Panel, Totals } from '@/components/page'
import { QueryView } from '@/components/states'
import { Badge } from '@/components/status'
import { addDays, formatDate, formatDateTime, formatMoney, formatQuantity, today } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'
import { lineNet, totals } from '@/lib/money'
import { outcomeOf } from './invitations'

interface Values {
  shippingAmount: number; deliveryDays: number; warrantyMonths: number; paymentTermDays: number; validUntil: string; terms: string
  lines: Array<{ rfqLineId: string; unitPrice: number; taxRate: number }>
}

const whole = (min: number, max: number, label: string) => ({ valueAsNumber: true, validate: (v: number) => (Number.isInteger(v) && v >= min && v <= max) || `${label} must be a whole number from ${min} to ${max}.` })

function QuoteForm({ rfq }: { rfq: PortalInvitation }) {
  const last = rfq.versions[0]
  const [failure, setFailure] = useState('')
  const [offer, setOffer] = useState<Values | null>(null)
  const { register, control, handleSubmit, setError, formState: { errors } } = useForm<Values>({
    defaultValues: {
      shippingAmount: last?.shippingAmount ?? 0, deliveryDays: last?.deliveryDays ?? NaN, warrantyMonths: last?.warrantyMonths ?? NaN, paymentTermDays: last?.paymentTermDays ?? NaN,
      validUntil: last && last.validUntil >= today() ? last.validUntil : addDays(today(), 30), terms: last?.terms ?? '',
      lines: rfq.lines.map((l) => { const old = last?.lines.find((x) => x.rfqLineId === l.id); return { rfqLineId: l.id, unitPrice: old?.unitPrice ?? NaN, taxRate: old?.taxRate ?? 0 } }),
    },
  })
  const values = useWatch({ control })
  const lines = rfq.lines.map((l, i) => ({ quantity: l.quantity, unitPrice: values.lines?.[i]?.unitPrice || 0, taxRate: values.lines?.[i]?.taxRate || 0 }))
  const figures = totals(lines, values.shippingAmount)
  const submit = useCommand<PortalInvitation>({
    success: 'Your quotation was submitted.', onSuccess: () => setOffer(null),
    onError: (error) => { setOffer(null); setFailure(placeErrors(error, setError, ['shippingAmount', 'deliveryDays', 'warrantyMonths', 'paymentTermDays', 'validUntil', 'terms'])); return true },
  })
  const send = () => {
    const body: SubmitQuoteRequest = { ...offer!, terms: offer!.terms.trim() || null }
    submit.mutate({ path: `/portal/invitations/${rfq.rfqId}/quote`, body })
  }

  return (
    <Panel title={last ? 'Revise your quotation' : 'Your quotation'} note={last ? `Version ${last.versionNo} is on record. A new version replaces it until the deadline.` : 'Buyers see prices only after the deadline. Competitors never see them.'}>
      <form noValidate onSubmit={(e) => void handleSubmit((v) => { setFailure(''); setOffer(v) })(e)} className="space-y-5">
        <FormError message={failure} />
        <div className="-mx-4 md:overflow-x-auto">
          <table role="table" className="grid-table stacks">
            <caption className="sr-only">Prices</caption>
            <thead role="rowgroup"><tr role="row">
              <th role="columnheader" scope="col">Item</th><th role="columnheader" scope="col" className="right">Quantity</th><th role="columnheader" scope="col">Unit price (RM)</th>
              <th role="columnheader" scope="col">Tax %</th><th role="columnheader" scope="col" className="right">Net amount</th>
            </tr></thead>
            <tbody role="rowgroup">
              {rfq.lines.map((l, i) => (
                <tr key={l.id} role="row">
                  <td role="cell" data-label="Item" className="lead"><ItemName {...l} /></td>
                  <td role="cell" data-label="Quantity" className="right">{formatQuantity(l.quantity)} {l.unitCode}</td>
                  <td role="cell" data-label="Unit price (RM)" className="stretch md:w-36">
                    <Field label={`Unit price for item ${l.lineNo}`} hideLabel error={errors.lines?.[i]?.unitPrice?.message}>
                      {(c) => <input {...c} type="number" inputMode="decimal" min={0} step="any" placeholder="0.00" {...register(`lines.${i}.unitPrice`, { valueAsNumber: true, validate: (v) => v > 0 || 'Enter a price above zero.' })} />}
                    </Field>
                  </td>
                  <td role="cell" data-label="Tax %" className="stretch md:w-24">
                    <Field label={`Tax percent for item ${l.lineNo}`} hideLabel error={errors.lines?.[i]?.taxRate?.message}>
                      {(c) => <input {...c} type="number" inputMode="decimal" min={0} max={100} step="any" {...register(`lines.${i}.taxRate`, { valueAsNumber: true, validate: (v) => (v >= 0 && v <= 100) || 'Between 0 and 100.' })} />}
                    </Field>
                  </td>
                  <td role="cell" data-label="Net amount" className="right md:pt-4.5">{formatMoney(lineNet(lines[i]!))}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-5">
          <Field label="Shipping (RM)" error={errors.shippingAmount?.message}>{(c) => <input {...c} type="number" inputMode="decimal" min={0} step="any" {...register('shippingAmount', { valueAsNumber: true, validate: (v) => v >= 0 || 'Enter zero or more.' })} />}</Field>
          <Field label="Delivery (days)" error={errors.deliveryDays?.message}>{(c) => <input {...c} type="number" inputMode="numeric" {...register('deliveryDays', whole(0, 730, 'Delivery'))} />}</Field>
          <Field label="Warranty (months)" error={errors.warrantyMonths?.message}>{(c) => <input {...c} type="number" inputMode="numeric" {...register('warrantyMonths', whole(0, 240, 'Warranty'))} />}</Field>
          <Field label="Payment terms (days)" error={errors.paymentTermDays?.message}>{(c) => <input {...c} type="number" inputMode="numeric" {...register('paymentTermDays', whole(0, 365, 'Payment terms'))} />}</Field>
          <Field label="Valid until" error={errors.validUntil?.message}>{(c) => <input {...c} type="date" min={today()} {...register('validUntil', { validate: (v) => v >= today() || 'Choose today or later.' })} />}</Field>
          <Field label="Notes and conditions" optional error={errors.terms?.message} className="sm:col-span-2 lg:col-span-5">{(c) => <textarea {...c} rows={2} maxLength={4000} {...register('terms')} />}</Field>
        </div>
        <Totals rows={[['Subtotal', formatMoney(figures.subtotal)], ['Tax', formatMoney(figures.tax)], ['Shipping', formatMoney(values.shippingAmount || 0)]]} total={formatMoney(figures.total)} />
        <div data-action-bar className="flex justify-end"><Button type="submit" variant="primary">{last ? 'Submit new version' : 'Submit quotation'}</Button></div>
      </form>
      <ConfirmDialog open={offer !== null} onClose={() => setOffer(null)} title="Submit this quotation?" action="Submit quotation" busy={submit.isPending} onConfirm={send}
        description={`Your offer totals ${formatMoney(figures.total)} and is valid until ${offer ? formatDate(offer.validUntil) : ''}. You can revise it until ${formatDateTime(rfq.deadline)}.`} />
    </Panel>
  )
}

export default function Invitation() {
  const { id } = useParams()
  const query = useGet<PortalInvitation>(`/portal/invitations/${id}`)
  const [declining, setDeclining] = useState(false)
  const decline = useCommand<PortalInvitation>({ success: 'The buyer was told that you will not quote.', onSuccess: () => setDeclining(false), onError: () => setDeclining(false) })
  return (
    <QueryView query={query} what="invitation" rows={8}>
      {(r) => {
        const [tone, label] = outcomeOf(r)
        return (
          <>
            <PageHeader title={r.title} reference={r.reference} status={<Badge tone={tone}>{label}</Badge>} actions={r.canQuote && r.invitationStatus === 'Invited' && <Button variant="quiet" onClick={() => setDeclining(true)}>Decline to quote</Button>} />
            {r.outcome === 'Won' && <Notice tone="ok" title="Your quotation was selected" actions={<ButtonLink to="/purchase-orders">Your purchase orders</ButtonLink>}>The purchase order reaches you here once it is approved and issued.</Notice>}
            {r.outcome === 'NotSelected' && <Notice tone="info" title="Another supplier was selected">Thank you for quoting. Your quotation stays on record below.</Notice>}
            <div className="space-y-5">
              <Panel>
                <Facts items={[['Quote by', formatDateTime(r.deadline)], ['Quotation number', r.quotationReference ?? 'Assigned when you submit'], ['Terms from the buyer', r.terms || 'None']]} />
              </Panel>
              {r.canQuote ? <QuoteForm key={r.versions.length} rfq={r} /> : (
                <Panel title="Requested items" flush><DataTable caption="Requested items" rows={r.lines} rowKey={(l) => l.id} columns={[
                  { header: 'Item', lead: true, cell: (l) => <ItemName {...l} /> }, { header: 'Quantity', align: 'right', cell: (l) => `${formatQuantity(l.quantity)} ${l.unitCode}` },
                ]} /></Panel>
              )}
              <Panel title="Files from the buyer" flush><Attachments owner="Rfq" id={r.rfqId} empty="The buyer did not attach anything." /></Panel>
              {r.quotationId && <Panel title="Your supporting files" flush><Attachments owner="Quotation" id={r.quotationId} empty="Add a brochure or specification if it helps your offer." /></Panel>}
              {r.versions.length > 0 && (
                <Panel title="Submitted versions" flush>
                  <DataTable caption="Submitted versions" rows={r.versions} rowKey={(v) => String(v.versionNo)} columns={[
                    { header: 'Version', lead: true, cell: (v) => <><span className="font-medium">Version {v.versionNo}</span><span className="block text-[0.8125rem] text-muted">{formatDateTime(v.submittedAt)}</span></> },
                    { header: 'Delivery', cell: (v) => `${v.deliveryDays} days` }, { header: 'Warranty', cell: (v) => `${v.warrantyMonths} months` },
                    { header: 'Valid until', cell: (v) => formatDate(v.validUntil) }, { header: 'Total', align: 'right', cell: (v) => formatMoney(v.total) },
                  ]} />
                </Panel>
              )}
            </div>
            <ConfirmDialog open={declining} onClose={() => setDeclining(false)} title="Decline to quote?" action="Decline" danger busy={decline.isPending} description="The buyer is told that you will not quote for this request."
              onConfirm={() => decline.mutate({ path: `/portal/invitations/${r.rfqId}/decline` })} />
          </>
        )
      }}
    </QueryView>
  )
}
