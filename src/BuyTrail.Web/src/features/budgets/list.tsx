import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { Link } from 'react-router-dom'
import { useCommand, useList, useLookups } from '@/api/hooks'
import type { BudgetDto, PagedResultOfBudgetDto } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Button } from '@/components/button'
import { DataTable, Pagination } from '@/components/data-table'
import { Dialog } from '@/components/dialog'
import { Field, FormError } from '@/components/field'
import { DepartmentFilter, FilterBar, SelectFilter } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { UtilizationBar, UtilizationLegend } from '@/components/utilization'
import { formatMoney, today } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'
import { useListParams } from '@/lib/use-list-params'

interface Values { fiscalYear: string; departmentId: string; categoryId: string; allocated: number; note: string }

function BudgetDialog({ budget, onClose }: { budget: BudgetDto | null; onClose: () => void }) {
  const lookups = useLookups()
  const [failure, setFailure] = useState('')
  const { register, handleSubmit, setError, formState: { errors } } = useForm<Values>({
    defaultValues: { fiscalYear: String(budget?.fiscalYear ?? today().slice(0, 4)), departmentId: budget?.departmentId ?? '', categoryId: budget?.categoryId ?? '', allocated: budget?.allocated ?? NaN, note: '' },
  })
  const save = useCommand<BudgetDto>({
    success: budget ? 'The allocation was changed.' : 'The budget was added.', onSuccess: onClose,
    onError: (error) => { setFailure(placeErrors(error, setError, ['fiscalYear', 'departmentId', 'categoryId', 'allocated', 'note'])); return true },
  })
  const submit = handleSubmit((v) => {
    setFailure('')
    save.mutate({
      path: budget ? `/budgets/${budget.id}` : '/budgets', method: budget ? 'PUT' : 'POST',
      body: { fiscalYear: Number(v.fiscalYear), departmentId: v.departmentId, categoryId: v.categoryId, allocated: v.allocated, note: v.note.trim() || null, rowVersion: budget?.rowVersion ?? null },
    })
  })
  const required = (message: string) => ({ required: message, disabled: !!budget })
  return (
    <Dialog open onClose={onClose} title={budget ? `Change allocation, ${budget.departmentName}` : 'Add a budget'}
      description={budget ? `FY${budget.fiscalYear}, ${budget.categoryName}. ${formatMoney(budget.reserved + budget.committed + budget.spent)} is already in use, so the allocation cannot go below that.` : 'One budget covers one department, one category and one fiscal year.'}>
      <form onSubmit={(e) => void submit(e)} noValidate className="space-y-4">
        <FormError message={failure} />
        {!budget && (
          <>
            <Field label="Fiscal year" error={errors.fiscalYear?.message}>
              {(c) => <select {...c} {...register('fiscalYear', required('Choose a year.'))}>{(lookups.data?.fiscalYears ?? []).map((y) => <option key={y} value={y}>{y}</option>)}</select>}
            </Field>
            <Field label="Department" error={errors.departmentId?.message}>
              {(c) => <select {...c} {...register('departmentId', required('Choose a department.'))}><option value="">Choose a department</option>{(lookups.data?.departments ?? []).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}</select>}
            </Field>
            <Field label="Category" error={errors.categoryId?.message}>
              {(c) => <select {...c} {...register('categoryId', required('Choose a category.'))}><option value="">Choose a category</option>{(lookups.data?.categories ?? []).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}</select>}
            </Field>
          </>
        )}
        <Field label="Allocation (RM)" error={errors.allocated?.message}>
          {(c) => <input {...c} type="number" inputMode="decimal" min={0} step="any" {...register('allocated', { valueAsNumber: true, validate: (v) => v >= 0 || 'Enter an amount of zero or more.' })} />}
        </Field>
        <Field label="Note for the ledger" optional={!budget} error={errors.note?.message}>
          {(c) => <textarea {...c} rows={2} maxLength={500} {...register('note', { validate: (v) => !budget || v.trim().length > 0 || 'Say why the allocation changes.' })} />}
        </Field>
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button onClick={onClose}>Go back</Button>
          <Button type="submit" variant="primary" busy={save.isPending}>{budget ? 'Save allocation' : 'Add budget'}</Button>
        </div>
      </form>
    </Dialog>
  )
}

export function BudgetTable() {
  const { can } = useAuth()
  const manage = can('budgets.manage')
  const lookups = useLookups()
  const list = useListParams(['fiscalYear', 'departmentId', 'categoryId'])
  const year = list.values.fiscalYear || today().slice(0, 4)
  const page = useList<PagedResultOfBudgetDto>('/budgets', { ...list.query, fiscalYear: year === 'all' ? '' : year })
  const [editing, setEditing] = useState<BudgetDto | 'new' | null>(null)

  return (
    <Panel flush title="Allocations" note={<UtilizationLegend />} actions={manage && <Button variant="primary" onClick={() => setEditing('new')}>Add budget</Button>}>
      <FilterBar list={list}>
        <SelectFilter list={list} name="fiscalYear" label="Fiscal year" all={`Current (${today().slice(0, 4)})`} options={[...(lookups.data?.fiscalYears ?? []).map((y) => ({ value: String(y), label: String(y) })), { value: 'all', label: 'All years' }]} />
        <DepartmentFilter list={list} />
        <SelectFilter list={list} name="categoryId" label="Category" all="All categories" options={(lookups.data?.categories ?? []).map((c) => ({ value: c.id, label: c.name }))} />
      </FilterBar>
      <QueryView query={page} what="budgets" rows={8}>
        {(data) => data.items.length === 0 ? <Empty title="No budgets found">{list.filtered ? 'Clear the filters or choose another fiscal year.' : 'Finance cannot approve requests until a budget exists for the department and category.'}</Empty> : (
          <>
            <DataTable caption="Budgets" rows={data.items} rowKey={(b) => b.id} sort={list.values.sort} onSort={(sort) => list.set({ sort })} columns={[
              { header: 'Department', sort: 'department', lead: true, cell: (b) => <><Link className="link" to={`/budgets/${b.id}`}>{b.departmentName}</Link><span className="block text-[0.8125rem] text-muted">{b.categoryName}, FY{b.fiscalYear}</span></> },
              { header: 'Use', cell: (b) => <span className="block w-32 md:w-full md:min-w-36 md:pt-1"><UtilizationBar label={`${b.departmentName}, ${b.categoryName}`} {...b} /></span> },
              { header: 'Allocated', sort: 'allocated', align: 'right', cell: (b) => formatMoney(b.allocated) },
              { header: 'Reserved', align: 'right', cell: (b) => formatMoney(b.reserved) },
              { header: 'Committed', align: 'right', cell: (b) => formatMoney(b.committed) },
              { header: 'Spent', sort: 'spent', align: 'right', cell: (b) => formatMoney(b.spent) },
              { header: 'Available', sort: 'available', align: 'right', cell: (b) => <span className="font-semibold">{formatMoney(b.available)}</span> },
              ...(manage ? [{ header: 'Change', action: true, cell: (b: BudgetDto) => <Button variant="row" onClick={() => setEditing(b)} aria-label={`Change allocation for ${b.departmentName}, ${b.categoryName}`}>Change</Button> }] : []),
            ]} />
            <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
          </>
        )}
      </QueryView>
      {editing && <BudgetDialog budget={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </Panel>
  )
}

export default function Budgets() {
  return (
    <>
      <PageHeader title="Budgets">Available is what is left after reservations, commitments and payments.</PageHeader>
      <BudgetTable />
    </>
  )
}
