const zone = 'Asia/Kuala_Lumpur'
const money = new Intl.NumberFormat('en-MY', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const whole = new Intl.NumberFormat('en-MY', { maximumFractionDigits: 0 })
const quantity = new Intl.NumberFormat('en-MY', { maximumFractionDigits: 4 })
const day = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: zone })
const plainDay = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })
const minute = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: zone })
const isoDay = new Intl.DateTimeFormat('en-CA', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit' })

export const formatMoney = (value: number) => `RM ${money.format(value)}`
export const formatWholeMoney = (value: number) => `RM ${whole.format(value)}`
export const formatQuantity = (value: number) => quantity.format(value)
export const formatPercent = (value: number) => `${quantity.format(Math.round(value * 10) / 10)}%`

/** Accepts a calendar date (2026-12-23) or an instant, and never shifts a calendar date across midnight. */
export const formatDate = (value: string | null | undefined) =>
  !value ? 'Not set' : value.length === 10 ? plainDay.format(new Date(`${value}T00:00:00Z`)) : day.format(new Date(value))

export const formatDateTime = (value: string | null | undefined) => (value ? minute.format(new Date(value)) : 'Not set')

export const formatMonth = (value: string) =>
  new Intl.DateTimeFormat('en-GB', { month: 'short', year: '2-digit', timeZone: 'UTC' }).format(new Date(`${value}-01T00:00:00Z`))

/** Today in Kuala Lumpur as yyyy-mm-dd, whatever the browser's own zone is. */
export const today = () => isoDay.format(new Date())

export const addDays = (date: string, days: number) => {
  const value = new Date(`${date}T00:00:00Z`)
  value.setUTCDate(value.getUTCDate() + days)
  return value.toISOString().slice(0, 10)
}

export function formatAge(since: string, now = new Date()) {
  const minutes = Math.max(0, Math.floor((now.getTime() - new Date(since).getTime()) / 60_000))
  if (minutes < 60) return minutes <= 1 ? 'just now' : `${minutes} min`
  const hours = Math.floor(minutes / 60)
  if (hours < 24) return hours === 1 ? '1 hour' : `${hours} hours`
  const days = Math.floor(hours / 24)
  return days === 1 ? '1 day' : `${days} days`
}

export const formatBytes = (size: number) => (size < 1024 * 1024 ? `${Math.max(1, Math.round(size / 1024))} KB` : `${(size / 1024 / 1024).toFixed(1)} MB`)

/** "PendingPaymentApproval" becomes "Pending payment approval". */
export const humanize = (value: string) => {
  const words = value.replace(/([a-z0-9])([A-Z])/g, '$1 $2').toLowerCase()
  return words.charAt(0).toUpperCase() + words.slice(1)
}

/** Converts a datetime-local value, read as Kuala Lumpur time, to an instant. */
export const localToInstant = (value: string) => new Date(`${value}:00+08:00`).toISOString()

export const instantToLocal = (value: string) => new Date(new Date(value).getTime() + 8 * 3_600_000).toISOString().slice(0, 16)
