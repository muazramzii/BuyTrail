import { zodResolver } from '@hookform/resolvers/zod'
import { Plus, Trash2 } from 'lucide-react'
import { useEffect, useState } from 'react'
import { useFieldArray, useForm, useWatch } from 'react-hook-form'
import { Navigate, useNavigate, useParams } from 'react-router-dom'
import { z } from '@/lib/zod'
import { useCommand, useGet, useLookups } from '@/api/hooks'
import type { Lookups, RequisitionDto, SaveRequisitionRequest } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Attachments } from '@/components/attachments'
import { Button, ButtonLink, IconButton } from '@/components/button'
import { ConfirmDialog } from '@/components/dialog'
import { Field, FormError } from '@/components/field'
import { Notice, PageHeader, Panel } from '@/components/page'
import { QueryView } from '@/components/states'
import { useToast } from '@/components/toast'
import { addDays, formatMoney, today } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'
import { lineNet, lineTax, sum, totals } from '@/lib/money'

const number = (what: string) => z.number({ error: `Enter ${what}.` })
const schema = z.object({
  title: z.string().trim().min(1, 'Give the request a title.').max(200),
  departmentId: z.string().min(1, 'Choose a department.'),
  costCentreId: z.string().min(1, 'Choose a cost centre.'),
  categoryId: z.string().min(1, 'Choose a category.'),
  requiredDate: z.string().min(1, 'Set the date you need this by.'),
  justification: z.string().trim().min(1, 'Explain why this is needed.').max(2000),
  lines: z.array(z.object({
    description: z.string().trim().min(1, 'Describe the item.').max(300),
    specification: z.string().max(1000),
    quantity: number('a quantity').positive('Must be more than zero.'),
    unitId: z.string().min(1, 'Choose a unit.'),
    unitPrice: number('a price').min(0, 'Cannot be negative.'),
    taxRate: number('a tax rate, or 0').min(0, 'Between 0 and 100.').max(100, 'Between 0 and 100.'),
  })).min(1, 'Add at least one item.'),
})
type Values = z.infer<typeof schema>

function RequisitionEditor({ lookups, saved }: { lookups: Lookups; saved?: RequisitionDto }) {
  const { user } = useAuth()
  const navigate = useNavigate()
  const toast = useToast()
  const [confirming, setConfirming] = useState(false)
  const [failure, setFailure] = useState('')
  const unit = lookups.units.find((u) => u.code === 'EA') ?? lookups.units[0]
  const blank = { description: '', specification: '', quantity: 1, unitId: unit?.id ?? '', unitPrice: NaN, taxRate: 0 }
  const allowed = lookups.departments.filter((d) => d.id === user!.departmentId || user!.managedDepartmentIds.includes(d.id))

  const { register, control, handleSubmit, setError, setValue, reset, formState: { errors, isDirty } } = useForm<Values>({
    resolver: zodResolver(schema),
    defaultValues: saved
      ? { ...saved, lines: saved.lines.map((l) => ({ ...l, specification: l.specification ?? '' })) }
      : { title: '', departmentId: user!.departmentId ?? '', costCentreId: '', categoryId: '', requiredDate: addDays(today(), 14), justification: '', lines: [blank] },
  })
  const { fields, append, remove } = useFieldArray({ control, name: 'lines' })
  const lines = useWatch({ control, name: 'lines' })
  const department = useWatch({ control, name: 'departmentId' })
  const centres = lookups.costCentres.filter((c) => c.departmentId === department)
  const figures = totals(lines.map((l) => ({ quantity: l.quantity || 0, unitPrice: l.unitPrice || 0, taxRate: l.taxRate || 0 })))

  const save = useCommand<RequisitionDto>({
    onError: (error) => {
      const rest = placeErrors(error, setError, ['title', 'departmentId', 'costCentreId', 'categoryId', 'requiredDate', 'justification', 'lines'])
      setConfirming(false)
      setFailure(rest || 'Some fields need attention.')
      return true
    },
  })
  const submit = useCommand<RequisitionDto>({ success: (r) => `${r.reference} was sent for approval.`, onError: (error) => { setConfirming(false); setFailure(error.message); return true } })
  const busy = save.isPending || submit.isPending

  const store = async (values: Values) => {
    setFailure('')
    if (saved && !isDirty) return saved
    const body: SaveRequisitionRequest = { ...values, lines: values.lines.map((l) => ({ ...l, specification: l.specification.trim() || null })), rowVersion: saved?.rowVersion ?? null }
    const result = await save.mutateAsync({ path: saved ? `/requisitions/${saved.id}` : '/requisitions', method: saved ? 'PUT' : 'POST', body })
    reset(values)
    return result
  }

  const saveDraft = handleSubmit(async (values) => {
    const result = await store(values).catch(() => null)
    if (!result) return
    toast.success(`${result.reference} was saved.`)
    navigate(saved ? `/requisitions/${result.id}` : `/requisitions/${result.id}/edit`, { replace: !saved })
  })

  const send = handleSubmit(async (values) => {
    const result = await store(values).catch(() => null)
    if (!result) return
    const done = await submit.mutateAsync({ path: `/requisitions/${result.id}/submit`, body: { rowVersion: result.rowVersion } }).catch(() => null)
    navigate(done ? `/requisitions/${result.id}` : `/requisitions/${result.id}/edit`, { replace: true })
  }, () => setConfirming(false))

  useEffect(() => {
    if (!isDirty) return
    const warn = (event: BeforeUnloadEvent) => event.preventDefault()
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [isDirty])

  return (
    <>
      <PageHeader title={saved ? saved.title : 'New purchase request'} reference={saved?.reference} />
      {saved?.status === 'RevisionRequired' && <Notice tone="wait" title="Changes were requested">{saved.statusReason}</Notice>}
      <form onSubmit={(e) => e.preventDefault()} noValidate className="space-y-5">
        <FormError message={failure} />
        <Panel title="What is this for?">
          <div className="grid gap-4 md:grid-cols-2 lg:grid-cols-4">
            <Field label="Title" error={errors.title?.message} className="md:col-span-2 lg:col-span-4">
              {(c) => <input {...c} maxLength={200} placeholder="Laptops for new developers" {...register('title')} />}
            </Field>
            <Field label="Department" error={errors.departmentId?.message}>
              {(c) => (
                <select {...c} {...register('departmentId', { onChange: () => setValue('costCentreId', '') })}>
                  <option value="">Choose a department</option>
                  {allowed.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
                </select>
              )}
            </Field>
            <Field label="Cost centre" error={errors.costCentreId?.message}>
              {(c) => (
                <select {...c} {...register('costCentreId')}>
                  <option value="">{department ? 'Choose a cost centre' : 'Choose a department first'}</option>
                  {centres.map((x) => <option key={x.id} value={x.id}>{x.code} {x.name}</option>)}
                </select>
              )}
            </Field>
            <Field label="Budget category" error={errors.categoryId?.message}>
              {(c) => (
                <select {...c} {...register('categoryId')}>
                  <option value="">Choose a category</option>
                  {lookups.categories.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
                </select>
              )}
            </Field>
            <Field label="Needed by" error={errors.requiredDate?.message}>
              {(c) => <input {...c} type="date" min={today()} {...register('requiredDate')} />}
            </Field>
            <Field label="Why is it needed?" hint="Approvers read this first." error={errors.justification?.message} className="md:col-span-2 lg:col-span-4">
              {(c) => <textarea {...c} rows={3} maxLength={2000} {...register('justification')} />}
            </Field>
          </div>
        </Panel>

        <Panel title="Items" note="All items share one budget category. Raise a separate request for another category." flush
          actions={<Button icon={<Plus aria-hidden className="size-4" />} onClick={() => append(blank)}>Add item</Button>}>
          {errors.lines?.message && <div className="p-4 pb-0"><FormError message={errors.lines.message} /></div>}
          <div className="md:overflow-x-auto">
            <table role="table" className="grid-table stacks">
              <caption className="sr-only">Requested items</caption>
              <thead role="rowgroup">
                <tr role="row">
                  {['Item', 'Quantity', 'Unit', 'Unit price (RM)', 'Tax %'].map((h) => <th key={h} role="columnheader" scope="col">{h}</th>)}
                  <th role="columnheader" scope="col" className="right">Amount</th>
                  <th role="columnheader" scope="col"><span className="sr-only">Remove</span></th>
                </tr>
              </thead>
              <tbody role="rowgroup">
                {fields.map((field, i) => {
                  const row = errors.lines?.[i]
                  const line = lines[i]
                  const value = { quantity: line?.quantity || 0, unitPrice: line?.unitPrice || 0, taxRate: line?.taxRate || 0 }
                  const name = `Item ${i + 1}`
                  return (
                    <tr key={field.id} role="row">
                      <td role="cell" data-label="Item" className="stretch md:w-[38%] md:min-w-64">
                        <Field label={`${name} description`} hideLabel error={row?.description?.message}>
                          {(c) => <input {...c} maxLength={300} placeholder="Item description" {...register(`lines.${i}.description`)} />}
                        </Field>
                        <Field label={`${name} specification`} hideLabel error={row?.specification?.message} className="mt-1.5">
                          {(c) => <input {...c} maxLength={1000} placeholder="Specification (optional)" {...register(`lines.${i}.specification`)} />}
                        </Field>
                      </td>
                      <td role="cell" data-label="Quantity" className="stretch md:w-24">
                        <Field label={`${name} quantity`} hideLabel error={row?.quantity?.message}>
                          {(c) => <input {...c} type="number" inputMode="decimal" min={0} step="any" {...register(`lines.${i}.quantity`, { valueAsNumber: true })} />}
                        </Field>
                      </td>
                      <td role="cell" data-label="Unit" className="stretch md:w-28">
                        <Field label={`${name} unit`} hideLabel error={row?.unitId?.message}>
                          {(c) => <select {...c} {...register(`lines.${i}.unitId`)}>{lookups.units.map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}</select>}
                        </Field>
                      </td>
                      <td role="cell" data-label="Unit price (RM)" className="stretch md:w-32">
                        <Field label={`${name} unit price`} hideLabel error={row?.unitPrice?.message}>
                          {(c) => <input {...c} type="number" inputMode="decimal" min={0} step="any" placeholder="0.00" {...register(`lines.${i}.unitPrice`, { valueAsNumber: true })} />}
                        </Field>
                      </td>
                      <td role="cell" data-label="Tax %" className="stretch md:w-20">
                        <Field label={`${name} tax percent`} hideLabel error={row?.taxRate?.message}>
                          {(c) => <input {...c} type="number" inputMode="decimal" min={0} max={100} step="any" {...register(`lines.${i}.taxRate`, { valueAsNumber: true })} />}
                        </Field>
                      </td>
                      <td role="cell" data-label="Amount" className="right md:pt-4.5">{formatMoney(sum([lineNet(value), lineTax(value)]))}</td>
                      <td role="cell" className="md:w-12">
                        <IconButton label={`Remove item ${i + 1}`} disabled={fields.length === 1} onClick={() => remove(i)} className="ml-auto"><Trash2 aria-hidden className="size-4" /></IconButton>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        </Panel>

        <Panel title="Supporting files" flush={!!saved}>
          {saved ? <Attachments owner="Requisition" id={saved.id} empty="Add a quote, a specification or a photo if it helps the approvers." /> : (
            <div className="flex flex-wrap items-center justify-between gap-3">
              <p className="text-quiet">Files are stored with the saved request.</p>
              <Button busy={save.isPending} onClick={() => void saveDraft()}>Save draft and add files</Button>
            </div>
          )}
        </Panel>

        <div data-action-bar className="panel sticky bottom-0 z-10 -mx-3 flex flex-wrap items-center justify-between gap-x-6 gap-y-3 rounded-none border-x-0 px-4 py-3 md:mx-0 md:rounded-panel md:border-x">
          <dl className="num flex flex-wrap gap-x-6 gap-y-1">
            <div className="hidden sm:block"><dt className="text-[0.8125rem] text-muted">Subtotal</dt><dd>{formatMoney(figures.subtotal)}</dd></div>
            <div className="hidden sm:block"><dt className="text-[0.8125rem] text-muted">Tax</dt><dd>{formatMoney(figures.tax)}</dd></div>
            <div><dt className="text-[0.8125rem] text-muted">Total</dt><dd className="font-semibold">{formatMoney(figures.total)}</dd></div>
          </dl>
          <div className="flex flex-wrap gap-2">
            <ButtonLink to={saved ? `/requisitions/${saved.id}` : '/requisitions'} variant="quiet">Cancel</ButtonLink>
            <Button busy={save.isPending && !confirming} disabled={busy} onClick={() => void saveDraft()}>Save draft</Button>
            <Button variant="primary" disabled={busy} onClick={() => void handleSubmit(() => setConfirming(true))()}>{saved?.status === 'RevisionRequired' ? 'Resubmit' : 'Submit'}</Button>
          </div>
        </div>
      </form>
      <ConfirmDialog open={confirming} onClose={() => setConfirming(false)} title="Send this request for approval?" action="Send for approval" busy={busy} onConfirm={() => void send()}
        description={`The request totals ${formatMoney(figures.total)}. You cannot edit it while your manager and finance are deciding.`} />
    </>
  )
}

export default function RequisitionForm() {
  const { id } = useParams()
  const lookups = useLookups()
  const saved = useGet<RequisitionDto>(id ? `/requisitions/${id}` : null)
  return (
    <QueryView query={lookups} what="form" rows={6}>
      {(data) => !id ? <RequisitionEditor key="new" lookups={data} /> : (
        <QueryView query={saved} what="request" rows={6}>
          {(r) => (r.canEdit ? <RequisitionEditor key={r.id + r.rowVersion} lookups={data} saved={r} /> : <Navigate to={`/requisitions/${r.id}`} replace />)}
        </QueryView>
      )}
    </QueryView>
  )
}
