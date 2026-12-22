import { CartesianGrid, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { MonthlySpend } from '@/api/types'
import { Empty } from '@/components/states'
import { formatMoney, formatMonth, formatWholeMoney } from '@/lib/format'
import { sum } from '@/lib/money'

const compact = (value: number) => (value >= 1_000 ? `${value / 1_000}k` : String(value))

export default function SpendingChart({ data }: { data: MonthlySpend[] }) {
  const total = sum(data.map((m) => m.amount))
  if (total === 0) return <Empty title="No payments in this period">Widen the dates, or record a payment to see it here.</Empty>
  const best = data.reduce((a, b) => (b.amount > a.amount ? b : a))
  return (
    <>
      <div role="img" aria-label={`Line chart of payments per month. Total ${formatMoney(total)}, highest in ${formatMonth(best.month)} at ${formatMoney(best.amount)}. The table below has every month.`} className="h-64">
        <ResponsiveContainer width="100%" height="100%">
          <LineChart data={data} margin={{ top: 8, right: 16, bottom: 0, left: 0 }}>
            <CartesianGrid stroke="#E3E7EF" vertical={false} />
            <XAxis dataKey="month" tickFormatter={formatMonth} tick={{ fill: '#5F6980', fontSize: 12 }} axisLine={{ stroke: '#7F899F' }} tickLine={false} minTickGap={16} />
            <YAxis tickFormatter={compact} tick={{ fill: '#5F6980', fontSize: 12 }} axisLine={false} tickLine={false} width={44} />
            <Tooltip cursor={{ stroke: '#7F899F', strokeWidth: 1 }} content={({ active, payload }) => {
              const point = payload?.[0]?.payload as MonthlySpend | undefined
              if (!active || !point) return null
              return <div className="num rounded-control bg-navy px-3 py-2 text-[0.8125rem] text-white"><p>{formatMonth(point.month)}</p><p className="font-semibold">{formatMoney(point.amount)}</p></div>
            }} />
            <Line type="linear" dataKey="amount" stroke="#4F46E5" strokeWidth={2} isAnimationActive={false}
              dot={{ r: 4, fill: '#4F46E5', stroke: '#fff', strokeWidth: 2 }} activeDot={{ r: 6, fill: '#4F46E5', stroke: '#fff', strokeWidth: 2 }} />
          </LineChart>
        </ResponsiveContainer>
      </div>
      <p className="mt-1 text-[0.8125rem] text-muted">Amounts in RM.</p>
      <details className="mt-2">
        <summary className="link inline-flex min-h-11 items-center md:min-h-8">Show the figures as a table</summary>
        <table className="grid-table mt-1">
          <thead><tr><th scope="col">Month</th><th scope="col" className="right">Paid</th></tr></thead>
          <tbody>{data.map((m) => <tr key={m.month}><td>{formatMonth(m.month)}</td><td className="right">{formatWholeMoney(m.amount)}</td></tr>)}</tbody>
        </table>
      </details>
    </>
  )
}
