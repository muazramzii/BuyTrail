// Mirrors the server: each line's net and tax round to cents, half away from zero. The server's figures always win.
const decimals = (value: number) => {
  const [mantissa = '', exponent] = String(value).split('e')
  const places = mantissa.split('.')[1]?.length ?? 0
  return Math.max(0, places - Number(exponent ?? 0))
}

const toBig = (value: number, places: number) => BigInt(value.toFixed(places).replace('.', ''))

/** Multiplies exactly as decimals, then rounds to two places. */
export function multiply(a: number, b: number, divisor = 1): number {
  if (!Number.isFinite(a) || !Number.isFinite(b)) return 0
  const pa = decimals(a)
  const pb = decimals(b)
  const product = toBig(a, pa) * toBig(b, pb)
  const scale = 10n ** BigInt(pa + pb) * BigInt(divisor)
  const doubled = (product < 0n ? -product : product) * 100n * 2n + scale
  const cents = doubled / (scale * 2n)
  return Number(product < 0n ? -cents : cents) / 100
}

export interface AmountLine {
  quantity: number
  unitPrice: number
  taxRate: number
}

export const lineNet = (line: AmountLine) => multiply(line.quantity, line.unitPrice)
export const lineTax = (line: AmountLine) => multiply(lineNet(line), line.taxRate, 100)
export const sum = (values: number[]) => values.reduce((total, value) => total + Math.round(value * 100), 0) / 100

export function totals(lines: AmountLine[], shipping = 0, rounding = 0) {
  const subtotal = sum(lines.map(lineNet))
  const tax = sum(lines.map(lineTax))
  return { subtotal, tax, total: sum([subtotal, tax, shipping || 0, rounding || 0]) }
}
