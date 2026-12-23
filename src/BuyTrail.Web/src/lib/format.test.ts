import { afterEach, describe, expect, it, vi } from 'vitest'
import { addDays, formatAge, formatDate, formatDateTime, formatMoney, humanize, instantToLocal, localToInstant, today } from './format'

describe('dates follow Kuala Lumpur', () => {
  afterEach(() => vi.useRealTimers())

  it('moves to the next day at 16:00 UTC', () => {
    vi.useFakeTimers({ now: new Date('2026-12-31T15:59:00Z') })
    expect(today()).toBe('2026-12-31')
    vi.setSystemTime(new Date('2026-12-31T16:00:00Z'))
    expect(today()).toBe('2027-01-01')
  })

  it('never shifts a plain date but converts an instant', () => {
    expect(formatDate('2026-03-01')).toBe('1 Mar 2026')
    expect(formatDate('2026-02-28T17:30:00Z')).toBe('1 Mar 2026')
    expect(formatDateTime('2026-02-28T17:30:00Z')).toBe('1 Mar 2026, 01:30')
    expect(formatDate(null)).toBe('Not set')
  })

  it('round-trips a deadline through the input format', () => {
    expect(localToInstant('2026-05-01T08:00')).toBe('2026-05-01T00:00:00.000Z')
    expect(instantToLocal('2026-05-01T00:00:00Z')).toBe('2026-05-01T08:00')
  })

  it('adds days across a month end', () => expect(addDays('2026-01-31', 1)).toBe('2026-02-01'))
})

describe('text', () => {
  it('formats ringgit with separators', () => expect(formatMoney(1234567.5)).toBe('RM 1,234,567.50'))
  it('turns codes into words', () => expect(humanize('PendingPaymentApproval')).toBe('Pending payment approval'))
  it('describes a waiting time', () => {
    const now = new Date('2026-01-02T12:00:00Z')
    expect(formatAge('2026-01-02T11:59:30Z', now)).toBe('just now')
    expect(formatAge('2026-01-02T09:00:00Z', now)).toBe('3 hours')
    expect(formatAge('2026-01-01T12:00:00Z', now)).toBe('1 day')
  })
})
