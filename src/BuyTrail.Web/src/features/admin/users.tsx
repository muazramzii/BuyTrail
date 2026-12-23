import { Copy } from 'lucide-react'
import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { useCommand, useGet, useList, useLookups } from '@/api/hooks'
import type { PagedResultOfSupplierDto, PagedResultOfUserDto, UserDto, UserWithPassword } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Button } from '@/components/button'
import { DataTable, Pagination } from '@/components/data-table'
import { ConfirmDialog, Dialog } from '@/components/dialog'
import { Checkbox, Field, FormError } from '@/components/field'
import { DepartmentFilter, FilterBar, SearchBox, SelectFilter } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { Badge } from '@/components/status'
import { useToast } from '@/components/toast'
import { formatDateTime, humanize } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'
import { useListParams } from '@/lib/use-list-params'

const roles = ['Employee', 'DepartmentManager', 'FinanceOfficer', 'FinanceManager', 'ProcurementOfficer', 'ReceivingOfficer', 'Auditor', 'Admin']
const roleLabel = (role: string) => (role === 'Admin' ? 'Administrator' : humanize(role))

interface Values { email: string; displayName: string; kind: 'staff' | 'supplier'; roles: string[]; departmentId: string; supplierId: string; receivingDepartmentIds: string[]; isActive: boolean }

function UserDialog({ user, onClose, onCreated, onReset }: { user: UserDto | null; onClose: () => void; onReset?: () => void; onCreated: (created: UserWithPassword) => void }) {
  const lookups = useLookups()
  const suppliers = useGet<PagedResultOfSupplierDto>('/suppliers', { pageSize: 100 })
  const [failure, setFailure] = useState('')
  const { register, control, handleSubmit, setError, formState: { errors } } = useForm<Values>({
    defaultValues: {
      email: user?.email ?? '', displayName: user?.displayName ?? '', kind: user?.supplierId ? 'supplier' : 'staff', roles: user?.roles ?? ['Employee'],
      departmentId: user?.departmentId ?? '', supplierId: user?.supplierId ?? '', receivingDepartmentIds: user?.receivingDepartmentIds ?? [], isActive: user?.isActive ?? true,
    },
  })
  const values = useWatch({ control })
  const staff = values.kind === 'staff'
  const onError = (e: Parameters<typeof placeErrors>[0]) => {
    setFailure(placeErrors(e, setError, ['email', 'displayName', 'departmentId', 'supplierId', 'roles', 'receivingDepartmentIds']))
    return true
  }
  const create = useCommand<UserWithPassword>({ onSuccess: onCreated, onError })
  const update = useCommand<UserDto>({ success: (u) => `${u.displayName} was saved.`, onSuccess: onClose, onError })
  const submit = handleSubmit((v) => {
    setFailure('')
    if (staff && !v.roles?.length) { setError('roles', { message: 'Choose at least one role.' }); return }
    const body = {
      email: v.email.trim(), displayName: v.displayName.trim(), isActive: v.isActive, concurrencyStamp: user?.concurrencyStamp ?? null,
      roles: staff ? v.roles : ['Supplier'], departmentId: staff ? v.departmentId || null : null, supplierId: staff ? null : v.supplierId || null,
      receivingDepartmentIds: staff && v.roles.includes('ReceivingOfficer') ? v.receivingDepartmentIds || [] : [],
    }
    if (user) update.mutate({ path: `/admin/users/${user.id}`, method: 'PUT', body })
    else create.mutate({ path: '/admin/users', body })
  })
  return (
    <Dialog open wide onClose={onClose} title={user ? `Edit ${user.displayName}` : 'Add a user'}>
      <form noValidate onSubmit={(e) => void submit(e)} className="space-y-4">
        <FormError message={failure} />
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Name" error={errors.displayName?.message}>{(c) => <input {...c} maxLength={150} {...register('displayName', { required: 'Enter the name.' })} />}</Field>
          <Field label="Email" hint="Used to sign in." error={errors.email?.message}>{(c) => <input {...c} type="email" maxLength={256} {...register('email', { required: 'Enter the email address.' })} />}</Field>
          <Field label="Account type">{(c) => <select {...c} {...register('kind')}><option value="staff">Staff</option><option value="supplier">Supplier portal</option></select>}</Field>
          {staff
            ? <Field label="Department" error={errors.departmentId?.message}>{(c) => <select {...c} {...register('departmentId', { validate: (v, f) => f.kind !== 'staff' || !!v || 'Choose a department.' })}><option value="">Choose a department</option>{(lookups.data?.departments ?? []).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}</select>}</Field>
            : <Field label="Supplier" error={errors.supplierId?.message}>{(c) => <select {...c} {...register('supplierId', { validate: (v, f) => f.kind !== 'supplier' || !!v || 'Choose a supplier.' })}><option value="">Choose a supplier</option>{(suppliers.data?.items ?? []).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select>}</Field>}
        </div>
        {staff && (
          <fieldset>
            <legend className="text-[0.8125rem] font-medium">Roles</legend>
            <div className="grid gap-x-4 sm:grid-cols-2">{roles.map((r) => <Checkbox key={r} label={roleLabel(r)} value={r} {...register('roles')} />)}</div>
            {errors.roles && <p role="alert" className="text-[0.8125rem] text-bad">{errors.roles.message}</p>}
          </fieldset>
        )}
        {staff && values.roles?.includes('ReceivingOfficer') && (
          <fieldset>
            <legend className="text-[0.8125rem] font-medium">Receives goods for</legend>
            <div className="grid gap-x-4 sm:grid-cols-2">{(lookups.data?.departments ?? []).map((d) => <Checkbox key={d.id} label={d.name} value={d.id} {...register('receivingDepartmentIds')} />)}</div>
            {errors.receivingDepartmentIds && <p role="alert" className="text-[0.8125rem] text-bad">{errors.receivingDepartmentIds.message}</p>}
          </fieldset>
        )}
        <Checkbox label="Active" hint="Turning this off signs the person out everywhere." {...register('isActive')} />
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">{onReset && <Button variant="quiet" className="sm:mr-auto" onClick={onReset}>Reset password</Button>}<Button onClick={onClose}>Go back</Button><Button type="submit" variant="primary" busy={create.isPending || update.isPending}>{user ? 'Save user' : 'Add user'}</Button></div>
      </form>
    </Dialog>
  )
}

function PasswordDialog({ created, onClose }: { created: UserWithPassword; onClose: () => void }) {
  const toast = useToast()
  const copy = () => navigator.clipboard.writeText(created.temporaryPassword).then(() => toast.success('The password was copied.'), () => toast.error('Copying is blocked by the browser. Select the password instead.'))
  return (
    <Dialog open onClose={onClose} title={`Temporary password for ${created.user.displayName}`} description="It is shown only once. Pass it on privately. It has to be changed at the first sign-in.">
      <div className="flex items-center gap-2 rounded-control border border-line bg-page px-3 py-2">
        <code className="min-w-0 grow text-base [overflow-wrap:anywhere] select-all">{created.temporaryPassword}</code>
        <Button icon={<Copy aria-hidden className="size-4" />} onClick={() => void copy()}>Copy</Button>
      </div>
      <div className="mt-5 flex justify-end"><Button variant="primary" onClick={onClose}>Done</Button></div>
    </Dialog>
  )
}

export function UsersPage() {
  const me = useAuth().user!
  const list = useListParams(['role', 'departmentId'])
  const page = useList<PagedResultOfUserDto>('/admin/users', list.query)
  const [editing, setEditing] = useState<UserDto | 'new' | null>(null)
  const [resetting, setResetting] = useState<UserDto | null>(null)
  const [created, setCreated] = useState<UserWithPassword | null>(null)
  const reset = useCommand<UserWithPassword>({ onSuccess: (r) => { setResetting(null); setCreated(r) }, onError: () => setResetting(null) })
  return (
    <>
      <PageHeader title="Users" actions={<Button variant="primary" onClick={() => setEditing('new')}>Add user</Button>} />
      <Panel flush>
        <FilterBar list={list}>
          <SearchBox list={list} placeholder="Name or email" />
          <SelectFilter list={list} name="role" label="Role" all="All roles" options={[...roles, 'Supplier'].map((r) => ({ value: r, label: roleLabel(r) }))} />
          <DepartmentFilter list={list} />
          <SelectFilter list={list} name="status" label="Status" all="Any status" options={[{ value: 'Active', label: 'Active' }, { value: 'Inactive', label: 'Inactive' }]} />
        </FilterBar>
        <QueryView query={page} what="users" rows={8}>
          {(data) => data.items.length === 0 ? <Empty title="No users match these filters" /> : (
            <>
              <DataTable caption="Users" rows={data.items} rowKey={(u) => u.id} sort={list.values.sort} onSort={(sort) => list.set({ sort })} columns={[
                { header: 'Name', sort: 'name', lead: true, cell: (u) => <><span className="font-medium">{u.displayName}</span><span className="block text-[0.8125rem] text-muted [overflow-wrap:anywhere]">{u.email}</span></> },
                { header: 'Roles', cell: (u) => <>{u.roles.map(roleLabel).join(', ')}<span className="block text-[0.8125rem] text-muted">{u.supplierName ?? u.departmentName}</span></> },
                { header: 'Last sign-in', sort: 'lastLoginAt', cell: (u) => <span className="num">{u.lastLoginAt ? formatDateTime(u.lastLoginAt) : 'Never'}</span> },
                { header: 'Status', cell: (u) => <Badge tone={u.isActive ? 'ok' : 'quiet'}>{u.isActive ? 'Active' : 'Inactive'}</Badge> },
                { header: 'Edit', action: true, cell: (u) => <Button variant="row" aria-label={`Edit ${u.displayName}`} onClick={() => setEditing(u)}>Edit</Button> },
              ]} />
              <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
            </>
          )}
        </QueryView>
      </Panel>
      {editing && <UserDialog user={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onReset={editing !== 'new' && editing.id !== me.id ? () => { setResetting(editing); setEditing(null) } : undefined} onCreated={(r) => { setEditing(null); setCreated(r) }} />}
      <ConfirmDialog open={resetting !== null} onClose={() => setResetting(null)} title={`Reset the password of ${resetting?.displayName ?? ''}?`} action="Reset password" danger busy={reset.isPending}
        description="The old password stops working and every open session is signed out. You get a temporary password to pass on." onConfirm={() => reset.mutate({ path: `/admin/users/${resetting!.id}/reset-password` })} />
      {created && <PasswordDialog created={created} onClose={() => setCreated(null)} />}
    </>
  )
}
