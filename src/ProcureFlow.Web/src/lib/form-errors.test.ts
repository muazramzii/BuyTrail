import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/api/client'
import { placeErrors } from './form-errors'

describe('placeErrors', () => {
  it('puts known fields on their inputs and returns the rest', () => {
    const setError = vi.fn()
    const error = new ApiError(422, 'validation', 'Check the form.', { 'lines[1].unitPrice': ['Too low.'], budget: ['No budget exists.'] })
    expect(placeErrors(error, setError, ['lines'])).toBe('No budget exists.')
    expect(setError).toHaveBeenCalledWith('lines.1.unitPrice', { type: 'server', message: 'Too low.' })
  })

  it('falls back to the message when there are no field errors', () =>
    expect(placeErrors(new ApiError(409, 'stale', 'Someone changed this.'), vi.fn(), [])).toBe('Someone changed this.'))
})
