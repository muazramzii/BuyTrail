import clsx from 'clsx'
import { Check, Clock, Minus, X } from 'lucide-react'
import { useGet } from '@/api/hooks'
import type { ApprovalDto, HistoryItem } from '@/api/types'
import { formatDateTime, humanize } from '@/lib/format'
import { QueryView, Empty } from './states'

export interface TimelineEntry {
  title: string
  state: 'done' | 'current' | 'waiting' | 'stopped'
  by?: string | null
  at?: string | null
  note?: string | null
}

const looks = {
  done: { Icon: Check, style: 'border-ok bg-ok-tint text-ok', word: 'Done' },
  current: { Icon: Clock, style: 'border-wait bg-wait-tint text-wait', word: 'In progress' },
  waiting: { Icon: Minus, style: 'border-field bg-white text-quiet', word: 'Not started' },
  stopped: { Icon: X, style: 'border-bad bg-bad-tint text-bad', word: 'Stopped' },
}

export function Timeline({ entries }: { entries: TimelineEntry[] }) {
  return (
    <ol>
      {entries.map((entry, i) => {
        const { Icon, style, word } = looks[entry.state]
        return (
          <li key={i} className="relative flex gap-3 pb-4 last:pb-0">
            {i < entries.length - 1 && <span aria-hidden className="absolute top-6 bottom-0 left-3 w-px -translate-x-1/2 bg-line" />}
            <span className={clsx('z-10 flex size-6 shrink-0 items-center justify-center rounded-full border', style)}>
              <Icon aria-hidden className="size-3.5" />
              <span className="sr-only">{word}</span>
            </span>
            <div className="min-w-0 [overflow-wrap:anywhere]">
              <p className="font-medium">{entry.title}</p>
              {(entry.by || entry.at) && <p className="text-[0.8125rem] text-muted">{[entry.by, entry.at && formatDateTime(entry.at)].filter(Boolean).join(', ')}</p>}
              {entry.note && <p className="mt-0.5 text-quiet">{entry.note}</p>}
            </div>
          </li>
        )
      })}
    </ol>
  )
}

const states = { Waiting: 'waiting', Pending: 'current', Approved: 'done', Rejected: 'stopped', Returned: 'stopped', Cancelled: 'waiting' } as const

/** Approval steps with who decided and why. */
export const approvalEntries = (approval: ApprovalDto | undefined): TimelineEntry[] =>
  (approval?.steps ?? []).filter((s) => s.status !== 'Cancelled').map((step) => {
    const decision = approval!.decisions.find((d) => d.stepName === step.name)
    return {
      title: decision ? `${step.name}: ${{ Approve: 'approved', Reject: 'rejected', Return: 'sent back' }[decision.kind]}` : step.name,
      state: states[step.status], by: decision?.actor ?? step.assignee ?? humanize(step.role), at: decision?.decidedAt, note: decision?.reason,
    }
  })

export function ApprovalRounds({ approvals }: { approvals: ApprovalDto[] }) {
  if (approvals.length === 0) return <Empty title="No approvals yet">Approval steps appear here once this document is submitted.</Empty>
  const rounds = [...approvals].sort((a, b) => b.createdAt.localeCompare(a.createdAt))
  return (
    <div className="divide-y divide-line">
      {rounds.map((a) => (
        <section key={a.id} className="p-4">
          <h3 className="mb-3 font-medium">{humanize(a.documentType)} approval, started {formatDateTime(a.createdAt)}</h3>
          <Timeline entries={approvalEntries(a)} />
        </section>
      ))}
    </div>
  )
}

const sessions: Record<string, string> = {
  'auth.login': 'Signed in', 'auth.login_failed': 'Sign-in failed', 'auth.logout': 'Signed out', 'auth.password_changed': 'Password changed', 'auth.token_reuse': 'Session ended, token used twice',
}

const subjects: Record<string, string> = { requisition: 'Request', rfq: 'RFQ', approval: 'Approval step', demo: 'Demo data' }

/** "order.short_closed" reads as "Order short closed". */
export const actionLabel = (action: string) => {
  if (sessions[action]) return sessions[action]
  const [subject = '', verb = ''] = action.split('.')
  return `${subjects[subject] ?? humanize(subject.replaceAll('_', ' '))} ${verb.replaceAll('_', ' ')}`
}

export function History({ path }: { path: string }) {
  const history = useGet<HistoryItem[]>(path)
  return (
    <QueryView query={history} what="history">
      {(items) => items.length === 0 ? <Empty title="Nothing recorded yet" /> : (
        <ol className="divide-y divide-line">
          {items.map((item, i) => (
            <li key={i} className="flex flex-col gap-x-6 gap-y-0.5 px-4 py-2.5 sm:flex-row sm:justify-between">
              <div className="min-w-0 [overflow-wrap:anywhere]">
                <p><span className="font-medium">{actionLabel(item.action)}</span> by {item.actor}</p>
                {item.reason && <p className="text-quiet">{item.reason}</p>}
              </div>
              <time dateTime={item.occurredAt} className="shrink-0 text-[0.8125rem] text-muted">{formatDateTime(item.occurredAt)}</time>
            </li>
          ))}
        </ol>
      )}
    </QueryView>
  )
}
