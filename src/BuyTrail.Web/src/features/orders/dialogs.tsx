import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { useCommand } from '@/api/hooks'
import type { OrderDto } from '@/api/types'
import { Button } from '@/components/button'
import { Dialog } from '@/components/dialog'
import { Field, FormError } from '@/components/field'
import { formatMoney, formatQuantity } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'
import { totals } from '@/lib/money'

interface Delivery { deliveryAddress: string; expectedDeliveryDate: string; terms: string }
const delivery = (o: OrderDto): Delivery => ({ deliveryAddress: o.current.deliveryAddress, expectedDeliveryDate: o.current.expectedDeliveryDate, terms: o.current.terms })

const Actions = ({ busy, label, onClose }: { busy: boolean; label: string; onClose: () => void }) => (
  <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end"><Button onClick={onClose}>Go back</Button><Button type="submit" variant="primary" busy={busy}>{label}</Button></div>
)

export function EditOrderDialog({ order, onClose }: { order: OrderDto; onClose: () => void }) {
  const [failure, setFailure] = useState('')
  const { register, handleSubmit, setError, formState: { errors } } = useForm<Delivery>({ defaultValues: delivery(order) })
  const save = useCommand<OrderDto>({ success: 'The draft was saved.', onSuccess: onClose, onError: (e) => { setFailure(placeErrors(e, setError, ['deliveryAddress', 'expectedDeliveryDate', 'terms'])); return true } })
  return (
    <Dialog open onClose={onClose} title={`Edit ${order.reference}`} description="Items and prices come from the approved award. Change them with an amendment after the order is issued.">
      <form noValidate className="space-y-4" onSubmit={(e) => void handleSubmit((v) => save.mutate({ path: `/purchase-orders/${order.id}`, method: 'PUT', body: { ...v, rowVersion: order.rowVersion } }))(e)}>
        <FormError message={failure} />
        <Field label="Delivery address" error={errors.deliveryAddress?.message}>{(c) => <textarea {...c} rows={2} maxLength={500} {...register('deliveryAddress', { required: 'Enter the delivery address.' })} />}</Field>
        <Field label="Expected delivery" error={errors.expectedDeliveryDate?.message}>{(c) => <input {...c} type="date" {...register('expectedDeliveryDate', { required: 'Set the date.' })} />}</Field>
        <Field label="Terms" optional error={errors.terms?.message}>{(c) => <textarea {...c} rows={3} maxLength={4000} {...register('terms')} />}</Field>
        <Actions busy={save.isPending} label="Save draft" onClose={onClose} />
      </form>
    </Dialog>
  )
}

interface Amendment extends Delivery { reason: string; shippingAmount: number; lines: Array<{ lineNo: number; quantity: number; unitPrice: number }> }

export function AmendDialog({ order, onClose }: { order: OrderDto; onClose: () => void }) {
  const [failure, setFailure] = useState('')
  const current = order.current
  const { register, control, handleSubmit, setError, formState: { errors } } = useForm<Amendment>({
    defaultValues: { ...delivery(order), reason: '', shippingAmount: current.shippingAmount, lines: current.lines.map(({ lineNo, quantity, unitPrice }) => ({ lineNo, quantity, unitPrice })) },
  })
  const values = useWatch({ control })
  const next = totals(current.lines.map((l, i) => ({ quantity: values.lines?.[i]?.quantity || 0, unitPrice: values.lines?.[i]?.unitPrice || 0, taxRate: l.taxRate })), values.shippingAmount)
  const change = Math.round((next.total - current.total) * 100) / 100
  const save = useCommand<OrderDto>({
    success: 'The amendment was sent to finance for approval.', onSuccess: onClose,
    onError: (e) => { setFailure(placeErrors(e, setError, ['deliveryAddress', 'expectedDeliveryDate', 'terms', 'reason', 'shippingAmount'])); return true },
  })
  return (
    <Dialog open wide onClose={onClose} title={`Amend ${order.reference}`} description={`Version ${current.versionNo} stays in force until finance approves and you issue the new version.`}>
      <form noValidate className="space-y-4" onSubmit={(e) => void handleSubmit((v) => { setFailure(''); save.mutate({ path: `/purchase-orders/${order.id}/amend`, body: { ...v, rowVersion: order.rowVersion } }) })(e)}>
        <FormError message={failure} />
        <Field label="Why does the order change?" error={errors.reason?.message}>{(c) => <textarea {...c} rows={2} maxLength={1000} {...register('reason', { validate: (v) => v.trim().length >= 5 || 'Give a reason of at least 5 characters.' })} />}</Field>
        <fieldset>
          <legend className="mb-1 text-[0.8125rem] font-medium">Items</legend>
          <ul className="divide-y divide-line rounded-control border border-line">
            {current.lines.map((l, i) => (
              <li key={l.lineNo} className="grid grid-cols-2 gap-3 p-3 sm:grid-cols-[1fr_7rem_8rem]">
                <p className="col-span-2 min-w-0 [overflow-wrap:anywhere] sm:col-span-1"><span className="font-medium">{l.description}</span><span className="block text-[0.8125rem] text-muted">{formatQuantity(l.accepted)} {l.unitCode} already accepted</span></p>
                <Field label={`Quantity, item ${l.lineNo}`} error={errors.lines?.[i]?.quantity?.message}>
                  {(c) => <input {...c} type="number" inputMode="decimal" step="any" min={l.accepted} {...register(`lines.${i}.quantity`, { valueAsNumber: true, validate: (v) => (v > 0 && v >= l.accepted) || `At least ${formatQuantity(Math.max(l.accepted, 0))}, and above zero.` })} />}
                </Field>
                <Field label={`Unit price, item ${l.lineNo}`} error={errors.lines?.[i]?.unitPrice?.message}>
                  {(c) => <input {...c} type="number" inputMode="decimal" step="any" min={0} {...register(`lines.${i}.unitPrice`, { valueAsNumber: true, validate: (v) => v > 0 || 'Enter a price above zero.' })} />}
                </Field>
              </li>
            ))}
          </ul>
        </fieldset>
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Shipping (RM)" error={errors.shippingAmount?.message}>{(c) => <input {...c} type="number" inputMode="decimal" min={0} step="any" {...register('shippingAmount', { valueAsNumber: true, validate: (v) => v >= 0 || 'Enter zero or more.' })} />}</Field>
          <Field label="Expected delivery" error={errors.expectedDeliveryDate?.message}>{(c) => <input {...c} type="date" {...register('expectedDeliveryDate', { required: 'Set the date.' })} />}</Field>
          <Field label="Delivery address" error={errors.deliveryAddress?.message} className="sm:col-span-2">{(c) => <textarea {...c} rows={2} maxLength={500} {...register('deliveryAddress', { required: 'Enter the delivery address.' })} />}</Field>
          <Field label="Terms" optional error={errors.terms?.message} className="sm:col-span-2">{(c) => <textarea {...c} rows={2} maxLength={4000} {...register('terms')} />}</Field>
        </div>
        <p className="num rounded-control bg-page px-3 py-2" aria-live="polite">New total <strong>{formatMoney(next.total)}</strong>{change !== 0 && `, ${formatMoney(Math.abs(change))} ${change > 0 ? 'more' : 'less'} than now`}</p>
        <Actions busy={save.isPending} label="Send for approval" onClose={onClose} />
      </form>
    </Dialog>
  )
}
