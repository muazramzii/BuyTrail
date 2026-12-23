import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { useCommand, useGet } from '@/api/hooks'
import type { OrderDto, ReceiptDto, SaveReceiptRequest } from '@/api/types'
import { Button, ButtonLink } from '@/components/button'
import { ConfirmDialog } from '@/components/dialog'
import { Field, FormError } from '@/components/field'
import { ItemName } from '@/components/item-table'
import { Notice, PageHeader, Panel } from '@/components/page'
import { QueryView } from '@/components/states'
import { useToast } from '@/components/toast'
import { formatQuantity, today } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'
import { OrderPicker } from './list'

interface Line { lineNo: number; description: string; unitCode: string; ordered: number; before: number; remaining: number }
interface Values { receivedDate: string; deliveryNoteNo: string; notes: string; lines: Array<{ acceptedQuantity: number; rejectedQuantity: number; rejectionReason: string }> }
interface Source { orderId: string; orderReference: string; title: string; supplierName: string; lines: Line[] }

const round = (value: number) => Math.round(value * 10_000) / 10_000

function ReceiptEditor({ source, saved }: { source: Source; saved?: ReceiptDto }) {
  const navigate = useNavigate()
  const toast = useToast()
  const [failure, setFailure] = useState('')
  const [confirming, setConfirming] = useState(false)
  const { register, control, handleSubmit, setValue, setError, formState: { errors } } = useForm<Values>({
    defaultValues: {
      receivedDate: saved?.receivedDate ?? today(), deliveryNoteNo: saved?.deliveryNoteNo ?? '', notes: saved?.notes ?? '',
      lines: source.lines.map((l) => {
        const line = saved?.lines.find((x) => x.lineNo === l.lineNo)
        return { acceptedQuantity: line?.acceptedQuantity ?? 0, rejectedQuantity: line?.rejectedQuantity ?? 0, rejectionReason: line?.rejectionReason ?? '' }
      }),
    },
  })
  const lines = useWatch({ control, name: 'lines' })
  const accepted = lines.reduce((t, l) => t + (l.acceptedQuantity || 0), 0)
  const rejected = lines.reduce((t, l) => t + (l.rejectedQuantity || 0), 0)

  const save = useCommand<ReceiptDto>({ onError: (e) => { setConfirming(false); setFailure(placeErrors(e, setError, ['receivedDate', 'deliveryNoteNo', 'notes'])); return true } })
  const post = useCommand<ReceiptDto>({ success: (r) => `${r.reference} was posted.` })

  const store = (values: Values) => {
    setFailure('')
    const body: SaveReceiptRequest = {
      purchaseOrderId: source.orderId, receivedDate: values.receivedDate, deliveryNoteNo: values.deliveryNoteNo.trim() || null, notes: values.notes.trim() || null,
      lines: values.lines.map((l, i) => ({ lineNo: source.lines[i]!.lineNo, acceptedQuantity: l.acceptedQuantity, rejectedQuantity: l.rejectedQuantity, rejectionReason: l.rejectionReason.trim() || null })),
      rowVersion: saved?.rowVersion ?? null,
    }
    return save.mutateAsync({ path: saved ? `/goods-receipts/${saved.id}` : '/goods-receipts', method: saved ? 'PUT' : 'POST', body }).catch(() => null)
  }
  const checked = (next: (values: Values) => void) => handleSubmit((values) => {
    if (accepted + rejected <= 0) { setFailure('Record a quantity on at least one item.'); return }
    next(values)
  })
  const saveDraft = checked(async (values) => {
    const result = await store(values)
    if (!result) return
    toast.success(`${result.reference} was saved as a draft.`)
    navigate(`/receiving/${result.id}`)
  })
  const saveAndPost = handleSubmit(async (values) => {
    const result = await store(values)
    if (!result) return
    await post.mutateAsync({ path: `/goods-receipts/${result.id}/post`, body: { rowVersion: result.rowVersion } }).catch(() => null)
    navigate(`/receiving/${result.id}`)
  })
  const quantity = (value: number) => (value >= 0 ? true : 'Enter zero or more.')

  return (
    <>
      <PageHeader title={saved ? `Edit ${saved.reference}` : 'Record a delivery'} reference={source.orderReference}>{source.title}, from {source.supplierName}</PageHeader>
      <form noValidate onSubmit={(e) => e.preventDefault()} className="space-y-5">
        <FormError message={failure} />
        <Panel title="Delivery">
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Date received" error={errors.receivedDate?.message}>{(c) => <input {...c} type="date" max={today()} {...register('receivedDate', { validate: (v) => (!v ? 'Set the date.' : v <= today() || 'The date cannot be in the future.') })} />}</Field>
            <Field label="Delivery note number" optional error={errors.deliveryNoteNo?.message}>{(c) => <input {...c} maxLength={100} {...register('deliveryNoteNo')} />}</Field>
            <Field label="Notes" optional error={errors.notes?.message} className="sm:col-span-2">{(c) => <textarea {...c} rows={2} maxLength={2000} {...register('notes')} />}</Field>
          </div>
        </Panel>
        <Panel title="Items delivered" note="Accept only what arrived in good condition. The supplier can bill accepted goods only." flush
          actions={<Button onClick={() => source.lines.forEach((l, i) => setValue(`lines.${i}.acceptedQuantity`, l.remaining, { shouldDirty: true, shouldValidate: true }))}>Accept all remaining</Button>}>
          <div className="md:overflow-x-auto">
            <table role="table" className="grid-table stacks">
              <caption className="sr-only">Items delivered</caption>
              <thead role="rowgroup"><tr role="row">
                <th role="columnheader" scope="col">Item</th><th role="columnheader" scope="col" className="right">Still to come</th><th role="columnheader" scope="col">Accepted</th>
                <th role="columnheader" scope="col">Rejected</th><th role="columnheader" scope="col">Why rejected</th>
              </tr></thead>
              <tbody role="rowgroup">
                {source.lines.map((l, i) => {
                  const row = errors.lines?.[i]
                  return (
                    <tr key={l.lineNo} role="row">
                      <td role="cell" data-label="Item" className="lead"><ItemName lineNo={l.lineNo} description={l.description} /></td>
                      <td role="cell" data-label="Still to come" className="right"><div>{formatQuantity(l.remaining)} {l.unitCode}<span className="block text-[0.8125rem] text-muted">{formatQuantity(l.before)} of {formatQuantity(l.ordered)} accepted before</span></div></td>
                      <td role="cell" data-label="Accepted" className="stretch md:w-28">
                        <Field label={`Accepted, item ${l.lineNo}`} hideLabel error={row?.acceptedQuantity?.message}>
                          {(c) => <input {...c} type="number" inputMode="decimal" min={0} max={l.remaining} step="any" {...register(`lines.${i}.acceptedQuantity`, { valueAsNumber: true, validate: (v) => (v <= l.remaining ? quantity(v) : `Only ${formatQuantity(l.remaining)} still to come.`) })} />}
                        </Field>
                      </td>
                      <td role="cell" data-label="Rejected" className="stretch md:w-28">
                        <Field label={`Rejected, item ${l.lineNo}`} hideLabel error={row?.rejectedQuantity?.message}>
                          {(c) => <input {...c} type="number" inputMode="decimal" min={0} step="any" {...register(`lines.${i}.rejectedQuantity`, { valueAsNumber: true, validate: quantity })} />}
                        </Field>
                      </td>
                      <td role="cell" data-label="Why rejected" className="stretch md:w-64">
                        <Field label={`Why rejected, item ${l.lineNo}`} hideLabel error={row?.rejectionReason?.message}>
                          {(c) => <input {...c} maxLength={500} placeholder="Damaged, wrong model" disabled={!(lines[i]!.rejectedQuantity > 0)} {...register(`lines.${i}.rejectionReason`, { validate: (v, form) => !(form.lines[i]!.rejectedQuantity > 0) || !!v?.trim() || 'Say why.' })} />}
                        </Field>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        </Panel>
        <div data-action-bar className="panel sticky bottom-0 z-10 -mx-3 flex flex-wrap items-center justify-between gap-x-6 gap-y-3 rounded-none border-x-0 px-4 py-3 md:mx-0 md:rounded-panel md:border-x">
          <p className="num" aria-live="polite"><strong>{formatQuantity(round(accepted))}</strong> accepted, <strong>{formatQuantity(round(rejected))}</strong> rejected</p>
          <div className="flex flex-wrap gap-2">
            <ButtonLink to={saved ? `/receiving/${saved.id}` : `/purchase-orders/${source.orderId}`} variant="quiet">Cancel</ButtonLink>
            <Button busy={save.isPending && !confirming} disabled={save.isPending || post.isPending} onClick={() => void saveDraft()}>Save draft</Button>
            <Button variant="primary" disabled={save.isPending || post.isPending} onClick={() => void checked(() => { setFailure(''); setConfirming(true) })()}>Post receipt</Button>
          </div>
        </div>
      </form>
      <ConfirmDialog open={confirming} onClose={() => setConfirming(false)} title="Post this receipt?" action="Post receipt" busy={save.isPending || post.isPending} onConfirm={() => void saveAndPost()}
        description={`${formatQuantity(round(accepted))} accepted and ${formatQuantity(round(rejected))} rejected against ${source.orderReference}. A posted receipt cannot be edited, only reversed by procurement.`} />
    </>
  )
}

function NewReceipt({ orderId }: { orderId: string }) {
  const order = useGet<OrderDto>(`/purchase-orders/${orderId}`)
  return (
    <QueryView query={order} what="purchase order" rows={6}>
      {(o) => !o.actions.receive ? (
        <><PageHeader title="Record a delivery" reference={o.reference} /><Notice tone="wait" title="Goods cannot be received on this order now" actions={<ButtonLink to={`/purchase-orders/${o.id}`}>Back to the order</ButtonLink>}>The order must be issued to the supplier and still open.</Notice></>
      ) : (
        <ReceiptEditor source={{
          orderId: o.id, orderReference: o.reference, title: o.title, supplierName: o.current.supplierName,
          lines: o.current.lines.map((l) => ({ lineNo: l.lineNo, description: l.description, unitCode: l.unitCode, ordered: l.quantity, before: l.accepted, remaining: round(l.quantity - l.accepted) })),
        }} />
      )}
    </QueryView>
  )
}

export default function ReceiptForm() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const saved = useGet<ReceiptDto>(id ? `/goods-receipts/${id}` : null)
  const orderId = params.get('orderId')
  if (!id) {
    return orderId ? <NewReceipt orderId={orderId} />
      : <OrderPicker title="Record a delivery" action="Record delivery" status="Issued,Acknowledged,PartiallyReceived" to={(o) => `/receiving/new?orderId=${o}`} empty="No orders are waiting for a delivery" />
  }
  return (
    <QueryView query={saved} what="receipt" rows={6}>
      {(r) => r.canEdit ? (
        <ReceiptEditor saved={r} source={{ orderId: r.purchaseOrderId, orderReference: r.orderReference, title: r.title, supplierName: r.supplierName, lines: r.lines.map((l) => ({ ...l, before: l.previouslyAccepted })) }} />
      ) : <Navigate to={`/receiving/${r.id}`} replace />}
    </QueryView>
  )
}
