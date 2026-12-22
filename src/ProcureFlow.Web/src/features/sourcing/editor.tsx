import { useState } from 'react'
import { Controller, useForm } from 'react-hook-form'
import { useCommand, useGet } from '@/api/hooks'
import type { PagedResultOfSupplierDto, RfqDto, ScoringWeights } from '@/api/types'
import { Button } from '@/components/button'
import { ConfirmDialog } from '@/components/dialog'
import { Checkbox, Field, FormError } from '@/components/field'
import { Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { formatDateTime, instantToLocal, localToInstant } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'
import { WeightsEditor, weightTotal } from './weights'

interface Values { title: string; terms: string; deadline: string; weights: ScoringWeights; supplierIds: string[] }

const valuesOf = (rfq: RfqDto): Values => ({
  title: rfq.title, terms: rfq.terms, deadline: rfq.deadline ? instantToLocal(rfq.deadline) : '', weights: rfq.weights, supplierIds: rfq.invitations.map((i) => i.supplierId),
})

export function RfqEditor({ rfq }: { rfq: RfqDto }) {
  // The version being edited. A colleague's save then shows as a conflict instead of replacing what was typed here.
  const [base, setBase] = useState(rfq)
  const suppliers = useGet<PagedResultOfSupplierDto>('/suppliers', { categoryId: rfq.categoryId, status: 'Active', pageSize: 100 })
  const [failure, setFailure] = useState('')
  const [publishing, setPublishing] = useState<Values | null>(null)
  const { register, control, handleSubmit, setError, reset, formState: { errors, isDirty } } = useForm<Values>({
    defaultValues: valuesOf(rfq),
  })
  const fail = (error: Parameters<typeof placeErrors>[0]) => {
    setPublishing(null)
    setFailure(placeErrors(error, setError, ['title', 'terms', 'deadline', 'supplierIds', 'weights']))
    return true
  }
  const save = useCommand<RfqDto>({ onError: fail })
  const publish = useCommand<RfqDto>({ success: (r) => `${r.reference} was sent to ${r.invitations.length} supplier${r.invitations.length === 1 ? '' : 's'}.`, onError: fail })

  const store = async (values: Values) => {
    setFailure('')
    const saved = await save.mutateAsync({
      path: `/rfqs/${rfq.id}`, method: 'PUT',
      body: { ...values, deadline: values.deadline ? localToInstant(values.deadline) : null, supplierIds: values.supplierIds || [], rowVersion: base.rowVersion },
    }).catch(() => null)
    if (saved) {
      setBase(saved)
      reset(valuesOf(saved))
    }
    return saved
  }
  const review = handleSubmit((values) => {
    let ok = true
    const flag = (field: 'deadline' | 'supplierIds' | 'weights', message: string) => { setError(field, { message }); ok = false }
    if (!values.deadline) flag('deadline', 'Set a quotation deadline.')
    else if (new Date(localToInstant(values.deadline)) <= new Date()) flag('deadline', 'The deadline must be in the future.')
    if (!values.supplierIds?.length) flag('supplierIds', 'Invite at least one supplier.')
    if (weightTotal(values.weights) !== 100) flag('weights', 'Scoring weights must add up to 100.')
    if (ok) setPublishing(values)
  })
  const send = async () => {
    const current = isDirty ? await store(publishing!) : base
    if (current) await publish.mutateAsync({ path: `/rfqs/${rfq.id}/publish`, body: { rowVersion: current.rowVersion } }).catch(() => null)
  }

  return (
    <Panel title="Prepare the RFQ" note="Suppliers see the title, terms, deadline and items. They never see your estimate or each other.">
      <form onSubmit={(e) => e.preventDefault()} noValidate className="space-y-5">
        <FormError message={failure} />
        <div className="grid gap-4 sm:grid-cols-[1fr_15rem]">
          <Field label="Title" error={errors.title?.message}>{(c) => <input {...c} maxLength={200} {...register('title', { required: 'Enter a title.' })} />}</Field>
          <Field label="Quotation deadline" hint="Kuala Lumpur time" error={errors.deadline?.message}>{(c) => <input {...c} type="datetime-local" {...register('deadline')} />}</Field>
          <Field label="Terms for suppliers" optional error={errors.terms?.message} className="sm:col-span-2">{(c) => <textarea {...c} rows={3} maxLength={4000} {...register('terms')} />}</Field>
        </div>
        <Controller control={control} name="weights" render={({ field }) => <WeightsEditor value={field.value} onChange={field.onChange} error={errors.weights?.message} />} />
        <fieldset>
          <legend className="text-[0.8125rem] font-medium">Suppliers to invite</legend>
          <QueryView query={suppliers} what="suppliers" rows={3}>
            {(data) => data.items.length === 0 ? <Empty title={`No active supplier is approved for ${rfq.categoryName}`}>Approve a supplier for this category first.</Empty> : (
              <div className="grid gap-x-4 sm:grid-cols-2">
                {data.items.map((s) => <Checkbox key={s.id} label={s.name} hint={s.userCount === 0 ? 'No portal account yet, so nobody can quote' : s.contactName} value={s.id} {...register('supplierIds')} />)}
              </div>
            )}
          </QueryView>
          {errors.supplierIds && <p role="alert" className="text-[0.8125rem] text-bad">{errors.supplierIds.message}</p>}
        </fieldset>
        <div data-action-bar className="flex flex-wrap gap-2 border-t border-line pt-4">
          <Button variant="primary" disabled={save.isPending} onClick={() => void review()}>Publish to suppliers</Button>
          <Button busy={save.isPending && !publishing} disabled={!isDirty} onClick={() => void handleSubmit(store)()}>Save draft</Button>
        </div>
      </form>
      <ConfirmDialog open={publishing !== null} onClose={() => setPublishing(null)} title="Publish this RFQ?" action="Publish" busy={save.isPending || publish.isPending} onConfirm={() => void send()}
        description={publishing ? `${publishing.supplierIds.length} supplier${publishing.supplierIds.length === 1 ? '' : 's'} can quote until ${formatDateTime(localToInstant(publishing.deadline))}. Items, terms and invitations are fixed after this.` : ''} />
    </Panel>
  )
}
