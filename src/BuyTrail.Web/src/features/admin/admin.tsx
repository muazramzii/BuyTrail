import clsx from 'clsx'
import { useRef } from 'react'
import { NavLink, Outlet, useLocation } from 'react-router-dom'
import { useCurrentInView } from '@/lib/use-scrollable'

const sections = [
  ['users', 'Users'], ['departments', 'Departments'], ['cost-centres', 'Cost centres'], ['categories', 'Categories'], ['units', 'Units'],
  ['budgets', 'Budgets'], ['fiscal-years', 'Fiscal years'], ['approval-thresholds', 'Approval limits'],
]

export function AdminLayout() {
  const strip = useRef<HTMLElement>(null)
  useCurrentInView(useLocation().pathname, strip)
  return (
    <div className="grid items-start gap-5 lg:grid-cols-[11rem_minmax(0,1fr)]">
      <nav ref={strip} aria-label="Administration" className="panel flex overflow-x-auto p-1 lg:sticky lg:top-20 lg:flex-col">
        {sections.map(([to, label]) => (
          <NavLink key={to} to={to!} className={({ isActive }) => clsx('flex min-h-11 items-center rounded-control px-3 font-medium whitespace-nowrap lg:min-h-9', isActive ? 'bg-brand-tint text-brand' : 'text-quiet hover:bg-page hover:text-ink active:bg-quiet-tint')}>{label}</NavLink>
        ))}
      </nav>
      <div className="min-w-0"><Outlet /></div>
    </div>
  )
}
