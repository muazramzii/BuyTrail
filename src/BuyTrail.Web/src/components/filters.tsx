import { Search } from 'lucide-react'
import type { ReactNode } from 'react'
import { useLookups } from '@/api/hooks'
import type { useListParams } from '@/lib/use-list-params'
import { useDebounced } from '@/lib/use-list-params'
import { Button } from './button'
import { Field } from './field'

type List = ReturnType<typeof useListParams>

export function SearchBox({ list, placeholder }: { list: List; placeholder: string }) {
  const [text, setText] = useDebounced(list.values.search ?? '', (search) => list.set({ search }))
  return (
    <Field label="Search" className="w-full sm:w-60">
      {(control) => (
        <div className="relative">
          <Search aria-hidden className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted" />
          <input {...control} type="search" style={{ paddingLeft: '2.25rem' }} placeholder={placeholder} value={text} onChange={(e) => setText(e.target.value)} />
        </div>
      )}
    </Field>
  )
}

export function SelectFilter({ list, name, label, all, options }: { list: List; name: string; label: string; all: string; options: Array<{ value: string; label: string }> }) {
  return (
    <Field label={label} className="w-full sm:w-42">
      {(control) => (
        <select {...control} value={list.values[name]} onChange={(e) => list.set({ [name]: e.target.value })}>
          <option value="">{all}</option>
          {options.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </select>
      )}
    </Field>
  )
}

export function DepartmentFilter({ list }: { list: List }) {
  const { data } = useLookups()
  if (!data || data.departments.length < 2) return null
  return <SelectFilter list={list} name="departmentId" label="Department" all="All departments" options={data.departments.map((d) => ({ value: d.id, label: d.name }))} />
}

export function DateFilter({ list, from = 'From', to = 'To' }: { list: List; from?: string; to?: string }) {
  return (
    <>
      {([['from', from], ['to', to]] as const).map(([key, label]) => (
        <Field key={key} label={label} className="w-[calc(50%-0.375rem)] sm:w-38">
          {(control) => <input {...control} type="date" value={list.values[key]} onChange={(e) => list.set({ [key]: e.target.value })} />}
        </Field>
      ))}
    </>
  )
}

export function FilterBar({ list, children }: { list: List; children: ReactNode }) {
  return (
    <div className="flex flex-wrap items-end gap-3 border-b border-line p-4">
      {children}
      {list.filtered && <Button variant="quiet" onClick={list.clear}>Clear filters</Button>}
    </div>
  )
}
