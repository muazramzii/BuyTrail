import { describe, expect, it } from 'vitest'
import { lineNet, lineTax, multiply, sum, totals } from './money'

describe('money', () => {
  it('rounds half away from zero on the exact decimal, not the binary float', () => {
    expect(multiply(1.005, 1)).toBe(1.01)
    expect(multiply(8.325, 1)).toBe(8.33)
    expect(multiply(-1.005, 1)).toBe(-1.01)
    expect(multiply(0.1, 0.2)).toBe(0.02)
  })

  it('copes with empty inputs and tiny exponents', () => {
    expect(multiply(NaN, 5)).toBe(0)
    expect(multiply(1e-7, 1)).toBe(0)
  })

  it('rounds net first and then the tax on it, per line', () => {
    const line = { quantity: 3, unitPrice: 33.335, taxRate: 6 }
    expect(lineNet(line)).toBe(100.01)
    expect(lineTax(line)).toBe(6)
    expect(totals([line, line], 10, -0.01)).toEqual({ subtotal: 200.02, tax: 12, total: 222.01 })
  })

  it('adds cents without drift', () => expect(sum(Array.from({ length: 10 }, () => 0.1))).toBe(1))
})
