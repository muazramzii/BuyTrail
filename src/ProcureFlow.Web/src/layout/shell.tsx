import * as Dialog from '@radix-ui/react-dialog'
import clsx from 'clsx'
import { Bell, ChevronDown, Menu, PanelLeftClose, PanelLeftOpen, Search, X } from 'lucide-react'
import { Suspense, useEffect, useState, type FormEvent } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { api } from '@/api/client'
import { useCommand, useGet } from '@/api/hooks'
import type { NotificationPage, PagedResultOfApprovalListItem } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { PageBoundary } from '@/components/boundary'
import { Button } from '@/components/button'
import { Popover } from '@/components/popover'
import { Empty, Loading, QueryView } from '@/components/states'
import { useToast } from '@/components/toast'
import { formatAge, humanize } from '@/lib/format'
import { useRealtime } from '@/lib/realtime'
import { navigation } from './navigation'

function Navigation({ collapsed, onNavigate }: { collapsed?: boolean; onNavigate?: () => void }) {
  const { can } = useAuth()
  const inbox = useGet<PagedResultOfApprovalListItem>(can('approvals.decide') ? '/approvals/inbox' : null, { pageSize: 1 })
  return (
    <nav aria-label="Main" className="flex-1 space-y-4 overflow-y-auto px-3 py-3">
      {navigation.map((group) => {
        const items = group.items.filter((item) => !item.permission || can(item.permission))
        if (items.length === 0) return null
        return (
          <div key={group.label}>
            {!collapsed && <p className="mb-1 px-2.5 text-[0.75rem] text-navy-label">{group.label}</p>}
            <ul className="space-y-0.5">
              {items.map(({ to, label, icon: Icon }) => {
                const waiting = to === '/approvals' ? inbox.data?.total ?? 0 : 0
                return (
                  <li key={to}>
                    <NavLink to={to} end={to === '/'} onClick={onNavigate} title={collapsed ? label : undefined}
                      className={({ isActive }) => clsx('flex min-h-11 items-center gap-2.5 rounded-control px-2.5 font-medium transition-colors md:min-h-9',
                        collapsed && 'justify-center', isActive ? 'bg-navy-raised text-white' : 'text-navy-text hover:bg-navy-raised/60 hover:text-white active:bg-navy-raised')}>
                      <Icon aria-hidden className="size-4 shrink-0" />
                      <span className={clsx(collapsed ? 'sr-only' : 'flex-1')}>{label}</span>
                      {waiting > 0 && <span className={clsx('num rounded-md bg-white px-1.5 text-[0.75rem] font-semibold text-navy', collapsed && 'sr-only')}>{waiting}<span className="sr-only"> waiting</span></span>}
                    </NavLink>
                  </li>
                )
              })}
            </ul>
          </div>
        )
      })}
    </nav>
  )
}

const Brand = ({ collapsed }: { collapsed?: boolean }) => (
  <Link to="/" className="flex items-center gap-2.5 rounded-control font-semibold text-white">
    <span aria-hidden className="flex size-8 shrink-0 items-center justify-center rounded-control bg-brand text-[0.8125rem] font-bold">PF</span>
    <span className={clsx('text-base tracking-tight', collapsed && 'sr-only')}>ProcureFlow</span>
  </Link>
)

const prefixes: Record<string, [string, string]> = {
  REQ: ['/requisitions', 'requisitions.view'], RFQ: ['/rfqs', 'rfqs.view'], PO: ['/purchase-orders', 'orders.view'],
  GRN: ['/goods-receipts', 'receipts.view'], INV: ['/invoices', 'invoices.view'],
}

/** Opens a document from the number printed on it. */
function FindDocument() {
  const { can } = useAuth()
  const navigate = useNavigate()
  const toast = useToast()
  const [text, setText] = useState('')
  const [busy, setBusy] = useState(false)
  const allowed = Object.entries(prefixes).filter(([, [, permission]]) => can(permission)).map(([prefix]) => prefix)
  if (allowed.length === 0) return null

  const open = async (event: FormEvent) => {
    event.preventDefault()
    const reference = text.trim().toUpperCase()
    const target = allowed.find((prefix) => reference.startsWith(`${prefix}-`))
    if (!target) return toast.error(`Type a full document number that starts with ${allowed.join(', ')}.`)
    setBusy(true)
    try {
      const [path] = prefixes[target]!
      const found = await api.get<{ items: Array<{ id: string; reference: string }> }>(path, { search: reference, pageSize: 5 })
      const exact = found.items.find((d) => d.reference === reference)
      if (!exact) return toast.error(`${reference} was not found, or you do not have access to it.`)
      setText('')
      navigate(`${path}/${exact.id}`)
    } catch {
      toast.error('The search did not finish. Try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <form role="search" onSubmit={(e) => void open(e)} className="relative hidden w-72 sm:block">
      <Search aria-hidden className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted" />
      <input aria-label="Open a document by number" className="control" style={{ paddingLeft: '2.25rem' }} placeholder={`Open ${allowed[0]}-2026-000001`}
        value={text} onChange={(e) => setText(e.target.value)} disabled={busy} />
    </form>
  )
}

function Notifications() {
  const page = useGet<NotificationPage>('/notifications', { pageSize: 6 })
  const command = useCommand()
  const unread = page.data?.unread ?? 0
  return (
    <Popover label={unread ? `Notifications, ${unread} unread` : 'Notifications'} className="fixed inset-x-3 top-16 w-auto sm:absolute sm:inset-x-auto sm:top-auto sm:w-96"
      button={<>
        <Bell aria-hidden className="size-4.5" />
        {unread > 0 && <span className="num rounded-md bg-brand px-1.5 text-[0.75rem] font-semibold text-white">{unread > 99 ? '99+' : unread}</span>}
      </>}>
      {(close) => (
        <>
          <div className="flex items-center justify-between gap-2 border-b border-line py-1.5 pr-1.5 pl-4">
            <h2 className="font-semibold">Notifications</h2>
            <Button variant="quiet" disabled={unread === 0} busy={command.isPending} onClick={() => command.mutate({ path: '/notifications/read-all' })}>Mark all as read</Button>
          </div>
          <QueryView query={page} what="notifications" rows={3}>
            {({ items }) => items.length === 0 ? <Empty title="Nothing new">You will hear about approvals, orders and payments that need you.</Empty> : (
              <ul className="max-h-96 divide-y divide-line overflow-y-auto">
                {items.map((n) => (
                  <li key={n.id}>
                    <Link to={n.link} className={clsx('block px-4 py-2.5 hover:bg-page active:bg-quiet-tint', !n.isRead && 'bg-brand-tint')}
                      onClick={() => { close(); if (!n.isRead) command.mutate({ path: `/notifications/${n.id}/read` }) }}>
                      <span className="flex justify-between gap-3"><span className="font-medium">{n.title}{!n.isRead && <span className="sr-only"> (unread)</span>}</span>
                        <span className="shrink-0 text-[0.8125rem] text-quiet">{formatAge(n.createdAt)}</span></span>
                      <span className="block text-quiet">{n.message}</span>
                    </Link>
                  </li>
                ))}
              </ul>
            )}
          </QueryView>
          <Link to="/notifications" onClick={close} className="link block border-t border-line px-4 py-3 text-center">See all notifications</Link>
        </>
      )}
    </Popover>
  )
}

function Account() {
  const { user, signOut } = useAuth()
  const [busy, setBusy] = useState(false)
  if (!user) return null
  const role = user.supplierName ?? [user.roles.map(humanize).join(', '), user.departmentName].filter(Boolean).join(', ')
  return (
    <Popover label={`Account, ${user.displayName}`} button={<>
      <span className="hidden max-w-44 truncate font-medium text-ink sm:block">{user.displayName}</span>
      <span aria-hidden className="flex size-7 items-center justify-center rounded-control bg-quiet-tint text-[0.75rem] font-semibold text-ink sm:hidden">
        {user.displayName.split(' ').map((p) => p[0]).slice(0, 2).join('')}
      </span>
      <ChevronDown aria-hidden className="size-4" />
    </>}>
      {(close) => (
        <>
          <div className="border-b border-line px-4 py-3 [overflow-wrap:anywhere]">
            <p className="font-semibold">{user.displayName}</p>
            <p className="text-[0.8125rem] text-muted">{user.email}</p>
            <p className="mt-1 text-[0.8125rem] text-quiet">{role}</p>
          </div>
          <div className="p-1.5">
            <Link to="/change-password" onClick={close} className="flex min-h-11 items-center rounded-control px-2.5 hover:bg-page active:bg-quiet-tint md:min-h-9">Change password</Link>
            <button type="button" disabled={busy} className="flex min-h-11 w-full items-center rounded-control px-2.5 text-left hover:bg-page active:bg-quiet-tint disabled:text-muted md:min-h-9"
              onClick={() => { setBusy(true); void signOut().finally(() => setBusy(false)) }}>Sign out</button>
          </div>
        </>
      )}
    </Popover>
  )
}

export function Shell() {
  const { user } = useAuth()
  const location = useLocation()
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem('pf-sidebar') === 'collapsed')
  const [drawer, setDrawer] = useState(false)
  useRealtime(user?.id)
  // Newer browsers return a promise from scrollTo, and React would run whatever an effect returns as its clean-up.
  useEffect(() => {
    void window.scrollTo(0, 0)
  }, [location.pathname])
  const toggle = () => {
    localStorage.setItem('pf-sidebar', collapsed ? 'open' : 'collapsed')
    setCollapsed(!collapsed)
  }

  return (
    <div className="flex min-h-dvh">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-control focus:bg-white focus:px-4 focus:py-2">Skip to content</a>
      <aside className={clsx('on-navy no-print sticky top-0 hidden h-dvh shrink-0 flex-col bg-navy lg:flex', collapsed ? 'w-16' : 'w-58')}>
        <div className={clsx('flex h-16 items-center', collapsed ? 'justify-center' : 'px-4')}><Brand collapsed={collapsed} /></div>
        <Navigation collapsed={collapsed} />
        <button type="button" onClick={toggle} aria-expanded={!collapsed} aria-label={collapsed ? 'Expand sidebar' : undefined}
          className={clsx('m-3 flex min-h-9 items-center gap-2.5 rounded-control px-2.5 text-navy-text hover:bg-navy-raised/60 hover:text-white active:bg-navy-raised', collapsed && 'justify-center')}>
          {collapsed ? <PanelLeftOpen aria-hidden className="size-4" /> : <><PanelLeftClose aria-hidden className="size-4" />Collapse</>}
        </button>
      </aside>

      <Dialog.Root open={drawer} onOpenChange={setDrawer}>
        <Dialog.Portal>
          <Dialog.Overlay className="fixed inset-0 z-40 bg-navy/45 lg:hidden" />
          <Dialog.Content aria-describedby={undefined} className="on-navy fixed inset-y-0 left-0 z-50 flex w-72 max-w-[85vw] flex-col bg-navy pb-[env(safe-area-inset-bottom)] lg:hidden">
            <Dialog.Title className="sr-only">Menu</Dialog.Title>
            <div className="flex h-16 items-center justify-between px-4">
              <Brand />
              <Dialog.Close aria-label="Close menu" className="flex size-11 items-center justify-center rounded-control text-navy-text hover:bg-navy-raised hover:text-white active:bg-navy-raised"><X aria-hidden className="size-5" /></Dialog.Close>
            </div>
            <Navigation onNavigate={() => setDrawer(false)} />
          </Dialog.Content>
        </Dialog.Portal>
      </Dialog.Root>

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="no-print sticky top-0 z-20 flex h-16 items-center justify-between gap-3 border-b border-line bg-white px-3 md:px-6">
          <Button variant="quiet" className="lg:hidden" icon={<Menu aria-hidden className="size-4" />} onClick={() => setDrawer(true)}>Menu</Button>
          <FindDocument />
          <div className="ml-auto flex items-center gap-1"><Notifications /><Account /></div>
        </header>
        <main id="main" tabIndex={-1} className="mx-auto w-full max-w-7xl flex-1 px-3 py-5 outline-none md:px-6 md:py-6">
          <PageBoundary path={location.pathname}><Suspense fallback={<Loading what="page" />}><Outlet /></Suspense></PageBoundary>
        </main>
      </div>
    </div>
  )
}
