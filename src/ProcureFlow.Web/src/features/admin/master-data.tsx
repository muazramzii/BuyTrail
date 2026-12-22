import { useState } from 'react'
import { useForm, type FieldValues, type Path } from 'react-hook-form'
import { useCommand, useGet } from '@/api/hooks'
import type { CostCentreDto, DepartmentDto, FiscalYearDto, NamedDto, PagedResultOfUserDto, ThresholdDto } from '@/api/types'
import { BudgetTable } from '@/features/budgets/list'
import { Button } from '@/components/button'
import { DataTable, type Column } from '@/components/data-table'
import { Dialog } from '@/components/dialog'
import { Checkbox, Field, FormError } from '@/components/field'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { Badge } from '@/components/status'
import { formatDate, formatMoney, humanize, today } from '@/lib/format'
import { placeErrors } from '@/lib/form-errors'

interface Input {
  name: string
  label: string
  kind?: 'text' | 'date' | 'number' | 'select' | 'checkbox'
  options?: Array<{ value: string; label: string }>
  /** Text of the empty choice. A select without it needs a choice. */
  none?: string
  hint?: string
  max?: number
  fixed?: boolean
}
interface Row { id: string; rowVersion: string }

interface TableProps<T extends Row> {
  path: string
  title: string
  about: string
  noun: string
  name: (row: T) => string
  columns: Column<T>[]
  inputs: Input[]
  blank: Partial<T>
}

function RowDialog<T extends Row>({ path, noun, name, inputs, blank, row, onClose }: TableProps<T> & { row: T | null; onClose: () => void }) {
  const [failure, setFailure] = useState('')
  const start = Object.fromEntries(inputs.map((i) => [i.name, (row ?? blank)[i.name as keyof T] ?? '']))
  const { register, handleSubmit, setError, formState: { errors } } = useForm<FieldValues>({ defaultValues: start })
  const save = useCommand<T>({ success: (saved) => `${name(saved)} was saved.`, onSuccess: onClose, onError: (e) => { setFailure(placeErrors(e, setError, inputs.map((i) => i.name))); return true } })
  const submit = handleSubmit((values) => {
    setFailure('')
    const body = Object.fromEntries(inputs.map((i) => [i.name, values[i.name] === '' ? null : i.fixed && row ? row[i.name as keyof T] : values[i.name]]))
    save.mutate({ path: row ? `${path}/${row.id}` : path, method: row ? 'PUT' : 'POST', body: { ...body, rowVersion: row?.rowVersion ?? null } })
  })
  return (
    <Dialog open onClose={onClose} title={row ? `Edit ${name(row)}` : `Add a ${noun}`}>
      <form noValidate onSubmit={(e) => void submit(e)} className="space-y-4">
        <FormError message={failure} />
        {inputs.map((i) => {
          const required = i.kind === 'checkbox' || i.none ? undefined : i.kind === 'select' ? `Choose a ${i.label.toLowerCase()}.` : `Enter the ${i.label.toLowerCase()}.`
          const field = register(i.name as Path<FieldValues>, { required, disabled: i.fixed && !!row, ...(i.kind === 'number' ? { valueAsNumber: true, validate: (v: number) => v >= 0 || 'Enter zero or more.' } : {}) })
          if (i.kind === 'checkbox') return <Checkbox key={i.name} label={i.label} hint={i.hint} {...field} />
          return (
            <Field key={i.name} label={i.label} hint={i.hint} optional={!!i.none} error={errors[i.name]?.message as string | undefined}>
              {(c) => i.kind === 'select'
                ? <select {...c} {...field}><option value="">{i.none ?? `Choose a ${i.label.toLowerCase()}`}</option>{i.options!.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}</select>
                : <input {...c} type={i.kind ?? 'text'} maxLength={i.max} step={i.kind === 'number' ? 'any' : undefined} {...field} />}
            </Field>
          )
        })}
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end"><Button onClick={onClose}>Go back</Button><Button type="submit" variant="primary" busy={save.isPending}>Save</Button></div>
      </form>
    </Dialog>
  )
}

/** One table and one form for every kind of reference data. */
function MasterTable<T extends Row>(props: TableProps<T>) {
  const { path, title, about, noun, name, columns } = props
  const query = useGet<T[]>(path)
  const [editing, setEditing] = useState<T | 'new' | null>(null)
  return (
    <>
      <PageHeader title={title} actions={<Button variant="primary" onClick={() => setEditing('new')}>Add {noun}</Button>}>{about}</PageHeader>
      <Panel flush>
        <QueryView query={query} what={title.toLowerCase()} rows={6}>
          {(rows) => rows.length === 0 ? <Empty title={`No ${title.toLowerCase()} yet`} /> : (
            <DataTable<T> caption={title} rows={rows} rowKey={(r) => r.id} columns={[...columns, { header: 'Edit', action: true, cell: (r) => <Button variant="row" aria-label={`Edit ${name(r)}`} onClick={() => setEditing(r)}>Edit</Button> }]} />
          )}
        </QueryView>
      </Panel>
      {editing && <RowDialog {...props} row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  )
}

const active = { name: 'isActive', label: 'Active', kind: 'checkbox', hint: 'Inactive entries stay on old documents but cannot be chosen for new ones.' } satisfies Input
const activeBadge = (on: boolean) => <Badge tone={on ? 'ok' : 'quiet'}>{on ? 'Active' : 'Inactive'}</Badge>
const codeAndName: Input[] = [{ name: 'code', label: 'Code', max: 20 }, { name: 'name', label: 'Name', max: 100 }]
const lead = <T extends { code: string; name: string }>(): Column<T> => ({ header: 'Name', lead: true, cell: (r) => <><span className="font-medium">{r.name}</span><span className="block text-[0.8125rem] text-muted">{r.code}</span></> })

export function DepartmentsPage() {
  const managers = useGet<PagedResultOfUserDto>('/admin/users', { role: 'DepartmentManager', status: 'Active', pageSize: 100 })
  const people = (managers.data?.items ?? []).map((u) => ({ value: u.id, label: u.displayName }))
  return (
    <MasterTable<DepartmentDto> path="/admin/departments" title="Departments" noun="department" name={(d) => d.name}
      about="The manager approves requests and awards. The alternate decides when the manager is the requester." blank={{ isActive: true }}
      inputs={[...codeAndName, { name: 'managerId', label: 'Manager', kind: 'select', options: people, none: 'No manager' }, { name: 'alternateApproverId', label: 'Alternate approver', kind: 'select', options: people, none: 'No alternate' }, active]}
      columns={[lead(), { header: 'Manager', cell: (d) => d.managerName ?? <span className="text-bad">None, approvals are blocked</span> }, { header: 'Alternate', cell: (d) => d.alternateApproverName ?? <span className="text-muted">None</span> }, { header: 'Status', cell: (d) => activeBadge(d.isActive) }]} />
  )
}

export function CostCentresPage() {
  const departments = useGet<DepartmentDto[]>('/admin/departments')
  return (
    <MasterTable<CostCentreDto> path="/admin/cost-centres" title="Cost centres" noun="cost centre" name={(c) => c.name} about="Every purchase request is charged to one cost centre." blank={{ isActive: true }}
      inputs={[...codeAndName, { name: 'departmentId', label: 'Department', kind: 'select', options: (departments.data ?? []).map((d) => ({ value: d.id, label: d.name })) }, active]}
      columns={[lead(), { header: 'Department', cell: (c) => c.departmentName }, { header: 'Status', cell: (c) => activeBadge(c.isActive) }]} />
  )
}

const Named = ({ path, title, noun, about }: { path: string; title: string; noun: string; about: string }) => (
  <MasterTable<NamedDto> path={path} title={title} noun={noun} about={about} name={(r) => r.name} blank={{ isActive: true }} inputs={[...codeAndName, active]} columns={[lead(), { header: 'Status', cell: (r) => activeBadge(r.isActive) }]} />
)
export const CategoriesPage = () => <Named path="/admin/categories" title="Categories" noun="category" about="Budgets are held per category, and suppliers are approved per category." />
export const UnitsPage = () => <Named path="/admin/units" title="Units" noun="unit" about="Units of measure for requested items." />

export function FiscalYearsPage() {
  const year = Number(today().slice(0, 4)) + 1
  return (
    <MasterTable<FiscalYearDto> path="/admin/fiscal-years" title="Fiscal years" noun="fiscal year" name={(f) => `FY${f.year}`} about="A request uses the budget of the open year that contains its submission date."
      blank={{ year, startDate: `${year}-01-01`, endDate: `${year}-12-31`, isOpen: true }}
      inputs={[{ name: 'year', label: 'Year', kind: 'number', fixed: true }, { name: 'startDate', label: 'Start date', kind: 'date' }, { name: 'endDate', label: 'End date', kind: 'date' }, { name: 'isOpen', label: 'Open', kind: 'checkbox', hint: 'New requests cannot use the budgets of a closed year.' }]}
      columns={[{ header: 'Year', lead: true, cell: (f) => <span className="num font-medium">FY{f.year}</span> }, { header: 'Starts', cell: (f) => formatDate(f.startDate) }, { header: 'Ends', cell: (f) => formatDate(f.endDate) }, { header: 'Status', cell: (f) => <Badge tone={f.isOpen ? 'ok' : 'quiet'}>{f.isOpen ? 'Open' : 'Closed'}</Badge> }]} />
  )
}

export function ThresholdsPage() {
  return (
    <MasterTable<ThresholdDto> path="/admin/approval-thresholds" title="Approval limits" noun="approval limit" name={(t) => t.stepName} about="Each limit adds one approval step to documents at or above its amount. Changes apply to documents submitted afterwards."
      blank={{ isActive: true, documentType: 'Requisition', role: 'FinanceManager' }}
      inputs={[
        { name: 'documentType', label: 'Document', kind: 'select', options: [{ value: 'Requisition', label: 'Purchase request' }, { value: 'Award', label: 'Award' }, { value: 'PurchaseOrder', label: 'Purchase order' }] },
        { name: 'minimumAmount', label: 'From amount (RM)', kind: 'number' },
        { name: 'role', label: 'Approver role', kind: 'select', options: [{ value: 'FinanceOfficer', label: 'Finance officer' }, { value: 'FinanceManager', label: 'Finance manager' }] },
        { name: 'stepName', label: 'Step name', max: 100 }, { ...active, hint: 'Inactive limits add no step.' },
      ]}
      columns={[
        { header: 'Step', lead: true, cell: (t) => <span className="font-medium">{t.stepName}</span> }, { header: 'Document', cell: (t) => (t.documentType === 'Requisition' ? 'Purchase request' : humanize(t.documentType)) },
        { header: 'Approver', cell: (t) => humanize(t.role) }, { header: 'From', align: 'right', cell: (t) => formatMoney(t.minimumAmount) }, { header: 'Status', cell: (t) => activeBadge(t.isActive) },
      ]} />
  )
}

export const BudgetsPage = () => <><PageHeader title="Budgets">Set how much each department may spend per category and year.</PageHeader><BudgetTable /></>
