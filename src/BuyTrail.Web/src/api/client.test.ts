import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError, setSignedOutHandler, withQuery } from './client'

const reply = (status: number, body: unknown = {}) => new Response(status === 204 ? null : JSON.stringify(body), { status })
const calls = () => vi.mocked(fetch).mock.calls.map(([url, init]) => `${init?.method} ${url as string}`)

describe('api client', () => {
  beforeEach(() => {
    document.cookie = 'bt_csrf=token-1'
    vi.stubGlobal('fetch', vi.fn())
  })
  afterEach(() => {
    vi.unstubAllGlobals()
    document.cookie = 'bt_csrf=; expires=Thu, 01 Jan 1970 00:00:00 GMT'
  })

  it('leaves empty filters out of the address', () => expect(withQuery('/x', { a: '', b: null, c: 0, d: 'y z' })).toBe('/x?c=0&d=y+z'))

  it('sends the CSRF token with changes only', async () => {
    vi.mocked(fetch).mockImplementation(async () => reply(200))
    await api.get('/a')
    await api.post('/b', {}, 'key-1')
    const headers = vi.mocked(fetch).mock.calls.map(([, init]) => init!.headers as Record<string, string>)
    expect(headers[0]).not.toHaveProperty('X-CSRF-Token')
    expect(headers[1]).toMatchObject({ 'X-CSRF-Token': 'token-1', 'Idempotency-Key': 'key-1' })
  })

  it('renews an expired session once for parallel requests, then repeats them', async () => {
    let renewed = false
    vi.mocked(fetch).mockImplementation(async (url) => {
      if (String(url).endsWith('/auth/refresh')) { renewed = true; return reply(204) }
      return renewed ? reply(200, { ok: true }) : reply(401)
    })
    await expect(Promise.all([api.get('/a'), api.get('/b')])).resolves.toEqual([{ ok: true }, { ok: true }])
    expect(calls().filter((c) => c.includes('refresh'))).toHaveLength(1)
  })

  it('reports a session that cannot be renewed', async () => {
    const signedOut = vi.fn()
    setSignedOutHandler(signedOut)
    vi.mocked(fetch).mockImplementation(async () => reply(401, { detail: 'Sign in to continue.', code: 'auth.required' }))
    await expect(api.get('/a')).rejects.toMatchObject({ status: 401 })
    expect(signedOut).toHaveBeenCalledOnce()
  })

  it('keeps the server\'s message and field errors', async () => {
    vi.mocked(fetch).mockImplementation(async () => reply(422, { code: 'validation', detail: 'Check the form.', errors: { 'lines[0].quantity': ['Must be more than zero.'] } }))
    const error = await api.post('/a').catch((e: ApiError) => e) as ApiError
    expect(error).toMatchObject({ code: 'validation', message: 'Check the form.', errors: { 'lines[0].quantity': ['Must be more than zero.'] } })
  })

  it('explains a lost connection', async () => {
    vi.mocked(fetch).mockRejectedValue(new TypeError('Failed to fetch'))
    await expect(api.get('/a')).rejects.toMatchObject({ code: 'network' })
  })
})
