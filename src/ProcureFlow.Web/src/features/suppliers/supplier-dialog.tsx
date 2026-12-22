import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { useCommand, useLookups } from '@/api/hooks'
import type { SupplierDto, SupplierStatus } from '@/api/types'
import { Button } from '@/components/button'
import { Dialog } from '@/components/dialog'
import { Checkbox, Field, FormError } from '@/components/field'
import { placeErrors } from '@/lib/form-errors'

const fields = [
  ['code', 'Supplier code', 20, 'Enter a code.'], ['name', 'Company name', 200, 'Enter the company name.'], ['registrationNo', 'Registration number', 50, 'Enter the registration number.'],
  ['taxNo', 'Tax number', 50, 'Enter the tax number.'], ['contactName', 'Contact person', 150, 'Enter a contact person.'], ['email', 'Email', 254, 'Enter an email address.'], ['phone', 'Phone', 50, 'Enter a phone number.'],
] as const
type Values = Record<(typeof fields)[number][0], string> & { address: string; status: SupplierStatus; categoryIds: string[] }

export function SupplierDialog({ supplier, onClose }: { supplier?: SupplierDto; onClose: () => void }) {
  const lookups = useLookups()
  const [failure, setFailure] = useState('')
  const { register, handleSubmit, setError, formState: { errors } } = useForm<Values>({
    defaultValues: supplier ?? { code: '', name: '', registrationNo: '', taxNo: '', contactName: '', email: '', phone: '', address: '', status: 'Active', categoryIds: [] },
  })
  const save = useCommand<SupplierDto>({
    success: (s) => `${s.name} was saved.`, onSuccess: onClose,
    onError: (error) => { setFailure(placeErrors(error, setError, [...fields.map((f) => f[0]), 'address', 'status', 'categoryIds'])); return true },
  })
  const submit = handleSubmit(({ categoryIds, ...values }) => {
    setFailure('')
    save.mutate({ path: supplier ? `/suppliers/${supplier.id}` : '/suppliers', method: supplier ? 'PUT' : 'POST', body: { ...values, categoryIds: categoryIds || [], rowVersion: supplier?.rowVersion ?? null } })
  })

  return (
    <Dialog open wide onClose={onClose} title={supplier ? `Edit ${supplier.name}` : 'Add a supplier'}>
      <form onSubmit={(e) => void submit(e)} noValidate className="space-y-4">
        <FormError message={failure} />
        <div className="grid gap-4 sm:grid-cols-2">
          {fields.map(([name, label, max, message]) => (
            <Field key={name} label={label} error={errors[name]?.message} className={name === 'name' ? 'sm:col-span-2 sm:row-start-1' : undefined}>
              {(c) => <input {...c} type={name === 'email' ? 'email' : 'text'} maxLength={max} {...register(name, { required: message })} />}
            </Field>
          ))}
          <Field label="Status" hint="Suspended suppliers cannot be invited or awarded." error={errors.status?.message}>
            {(c) => <select {...c} {...register('status')}><option value="Active">Active</option><option value="Suspended">Suspended</option></select>}
          </Field>
          <Field label="Address" error={errors.address?.message} className="sm:col-span-2">
            {(c) => <textarea {...c} rows={2} maxLength={500} {...register('address', { required: 'Enter the address.' })} />}
          </Field>
        </div>
        <fieldset>
          <legend className="text-[0.8125rem] font-medium">Approved categories</legend>
          <div className="grid gap-x-4 sm:grid-cols-2">
            {(lookups.data?.categories ?? []).map((c) => <Checkbox key={c.id} label={c.name} value={c.id} {...register('categoryIds')} />)}
          </div>
          {errors.categoryIds && <p className="text-[0.8125rem] text-bad">{errors.categoryIds.message}</p>}
        </fieldset>
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button onClick={onClose}>Go back</Button>
          <Button type="submit" variant="primary" busy={save.isPending}>Save supplier</Button>
        </div>
      </form>
    </Dialog>
  )
}
