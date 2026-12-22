import clsx from 'clsx'
import { Link } from 'react-router-dom'
import { useCommand, useList } from '@/api/hooks'
import type { NotificationPage } from '@/api/types'
import { Button } from '@/components/button'
import { Pagination } from '@/components/data-table'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { formatDateTime } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

export default function NotificationsPage() {
  const list = useListParams()
  const page = useList<NotificationPage>('/notifications', { page: list.query.page, pageSize: 20 })
  const command = useCommand()
  return (
    <>
      <PageHeader title="Notifications" actions={
        <Button disabled={!page.data?.unread} busy={command.isPending} onClick={() => command.mutate({ path: '/notifications/read-all' })}>Mark all as read</Button>
      } />
      <Panel flush>
        <QueryView query={page} what="notifications">
          {(data) => data.items.length === 0 ? <Empty title="No notifications yet">You will hear about approvals, orders and payments that need you.</Empty> : (
            <>
              <ul className="divide-y divide-line">
                {data.items.map((n) => (
                  <li key={n.id}>
                    <Link to={n.link} onClick={() => !n.isRead && command.mutate({ path: `/notifications/${n.id}/read` })}
                      className={clsx('flex flex-col justify-between gap-x-6 px-4 py-3 hover:bg-page active:bg-quiet-tint sm:flex-row', !n.isRead && 'bg-brand-tint')}>
                      <span className="min-w-0"><span className="block font-medium">{n.title}{!n.isRead && <span className="sr-only"> (unread)</span>}</span><span className="text-quiet">{n.message}</span></span>
                      <time dateTime={n.createdAt} className="shrink-0 text-[0.8125rem] text-quiet">{formatDateTime(n.createdAt)}</time>
                    </Link>
                  </li>
                ))}
              </ul>
              <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
            </>
          )}
        </QueryView>
      </Panel>
    </>
  )
}
