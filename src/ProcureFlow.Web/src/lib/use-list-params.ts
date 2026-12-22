import { useCallback, useEffect, useMemo, useState } from 'react'
import { useSearchParams } from 'react-router-dom'

/** Keeps filters, sorting and the page number in the address, so a list can be shared or reloaded. */
export function useListParams(keys: string[] = []) {
  const [params, setParams] = useSearchParams()
  const all = ['page', 'search', 'status', 'sort', ...keys]
  const text = params.toString()
  const values = useMemo(() => Object.fromEntries(all.map((key) => [key, params.get(key) ?? ''])) as Record<string, string>, [text, all.join()])

  const set = useCallback((changes: Record<string, string>) => setParams((p) => {
    if (!('page' in changes)) p.delete('page')
    for (const [key, value] of Object.entries(changes)) if (value) p.set(key, value)
      else p.delete(key)
    return p
  }, { replace: true }), [setParams])

  const query = { pageSize: 20, ...values, page: values.page || 1 }
  const filtered = Object.entries(values).some(([key, value]) => value && !['page', 'sort'].includes(key))
  const clear = () => set(Object.fromEntries(all.filter((k) => k !== 'sort').map((k) => [k, ''])))
  return { values, set, query, filtered, clear }
}

/** Text that follows typing at once and reports back after a pause. */
export function useDebounced(value: string, commit: (value: string) => void, delay = 300) {
  const [text, setText] = useState(value)
  useEffect(() => setText(value), [value])
  useEffect(() => {
    if (text === value) return
    const timer = setTimeout(() => commit(text), delay)
    return () => clearTimeout(timer)
  }, [text])
  return [text, setText] as const
}
