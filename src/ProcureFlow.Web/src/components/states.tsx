import type { UseQueryResult } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import { ApiError } from '@/api/client'
import { Button, ButtonLink } from './button'

export function Loading({ what, rows = 4 }: { what: string; rows?: number }) {
  return (
    <div role="status" className="p-4">
      <p className="mb-3 text-muted">Loading {what}</p>
      <div aria-hidden className="space-y-2.5">
        {Array.from({ length: rows }, (_, i) => <div key={i} className="h-4 rounded bg-quiet-tint" style={{ width: `${92 - (i % 3) * 14}%` }} />)}
      </div>
    </div>
  )
}

export function Empty({ title, children, action }: { title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <div className="px-4 py-10 text-center">
      <p className="font-semibold">{title}</p>
      {children && <p className="mx-auto mt-1 max-w-prose text-muted">{children}</p>}
      {action && <div className="mt-4 flex justify-center">{action}</div>}
    </div>
  )
}

export function Failure({ error, what, retry }: { error: unknown; what: string; retry?: () => void }) {
  const known = error instanceof ApiError ? error : null
  if (known?.status === 403) return <Forbidden />
  if (known?.status === 404) return <Empty title={`This ${what} could not be found`} action={<ButtonLink to="/">Back to the dashboard</ButtonLink>}>It may not exist, or it belongs to a department or supplier you cannot see.</Empty>
  return (
    <div role="alert" className="px-4 py-10 text-center">
      <p className="font-semibold">The {what} did not load</p>
      <p className="mx-auto mt-1 max-w-prose text-muted">{known?.message ?? 'Something went wrong on this page.'}</p>
      {known?.correlationId && <p className="mt-1 text-[0.8125rem] text-muted">Reference for support: {known.correlationId}</p>}
      {retry && <div className="mt-4 flex justify-center"><Button onClick={retry}>Try again</Button></div>}
    </div>
  )
}

export function Forbidden() {
  return (
    <Empty title="You do not have access to this page" action={<ButtonLink to="/">Back to the dashboard</ButtonLink>}>
      Your role does not include it. If you need it for your work, ask an administrator to change your roles.
    </Empty>
  )
}

/** Shows loading and error states, then hands the data to the page. */
export function QueryView<T>({ query, what, rows, children }: { query: UseQueryResult<T>; what: string; rows?: number; children: (data: T) => ReactNode }) {
  if (query.data !== undefined) return <>{children(query.data)}</>
  if (query.isError) return <Failure error={query.error} what={what} retry={() => void query.refetch()} />
  return <Loading what={what} rows={rows} />
}
