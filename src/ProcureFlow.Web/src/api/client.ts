export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    message: string,
    readonly errors: Record<string, string[]> = {},
    readonly correlationId = '',
  ) {
    super(message)
    this.name = 'ApiError'
  }
}

export const isStale = (error: unknown) => error instanceof ApiError && error.status === 409

const base = '/api/v1'
let onSignedOut: () => void = () => {}
export const setSignedOutHandler = (handler: () => void) => {
  onSignedOut = handler
}

export const csrfToken = () => /(?:^|;\s*)pf_csrf=([^;]+)/.exec(document.cookie)?.[1] ?? ''

type Query = Record<string, string | number | boolean | null | undefined>

export function withQuery(path: string, query?: Query) {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(query ?? {})) if (value !== undefined && value !== null && value !== '') search.set(key, String(value))
  const text = search.toString()
  return text ? `${path}?${text}` : path
}

interface Options {
  method?: string
  body?: unknown
  query?: Query
  idempotencyKey?: string
  signal?: AbortSignal
}

function send(path: string, { method = 'GET', body, query, idempotencyKey, signal }: Options) {
  const headers: Record<string, string> = { Accept: 'application/json' }
  if (method !== 'GET') headers['X-CSRF-Token'] = csrfToken()
  if (idempotencyKey) headers['Idempotency-Key'] = idempotencyKey
  if (body !== undefined && !(body instanceof FormData)) headers['Content-Type'] = 'application/json'
  return fetch(withQuery(base + path, query), {
    method, headers, signal, credentials: 'same-origin',
    body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body),
  })
}

let refreshing: Promise<boolean> | null = null

/** Tabs share one refresh token, so only one of them may rotate it at a time. */
export function refreshSession(): Promise<boolean> {
  if (!csrfToken()) return Promise.resolve(false)
  const rotate = async () => (await send('/auth/refresh', { method: 'POST' })).ok
  refreshing ??= (navigator.locks ? navigator.locks.request('pf-refresh', rotate) : rotate()).catch(() => false).finally(() => {
    refreshing = null
  })
  return refreshing
}

async function toError(response: Response) {
  const problem = await response.json().catch(() => null)
  return new ApiError(response.status, problem?.code ?? 'unknown', problem?.detail ?? 'The server did not answer as expected. Try again in a moment.',
    problem?.errors ?? {}, problem?.correlationId ?? '')
}

export async function request<T>(path: string, options: Options = {}): Promise<T> {
  let response: Response
  try {
    response = await send(path, options)
    if (response.status === 401 && !path.startsWith('/auth/login')) {
      if (await refreshSession()) response = await send(path, options)
      if (response.status === 401) onSignedOut()
    }
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError(0, 'network', 'Could not reach the server. Check your connection and try again.')
  }
  if (!response.ok) throw await toError(response)
  if (response.status === 204) return undefined as T
  return (await response.json()) as T
}

export const api = {
  get: <T>(path: string, query?: Query, signal?: AbortSignal) => request<T>(path, { query, signal }),
  post: <T>(path: string, body?: unknown, idempotencyKey?: string) => request<T>(path, { method: 'POST', body: body ?? {}, idempotencyKey }),
  put: <T>(path: string, body: unknown) => request<T>(path, { method: 'PUT', body }),
  delete: (path: string) => request<void>(path, { method: 'DELETE' }),
  upload: <T>(path: string, file: File, query: Query) => {
    const body = new FormData()
    body.append('file', file)
    return request<T>(path, { method: 'POST', body, query })
  },
}

/** Downloads through the API client so an expired session is renewed first. */
export async function download(path: string, query?: Query) {
  let response = await send(path, { query })
  if (response.status === 401 && (await refreshSession())) response = await send(path, { query })
  if (!response.ok) throw await toError(response)
  const header = response.headers.get('Content-Disposition') ?? ''
  const name = /filename\*=UTF-8''([^;]+)/.exec(header)?.[1] ?? /filename="?([^";]+)"?/.exec(header)?.[1] ?? 'download'
  const url = URL.createObjectURL(await response.blob())
  const anchor = document.createElement('a')
  anchor.href = url
  anchor.download = decodeURIComponent(name)
  anchor.click()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}
