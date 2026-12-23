import clsx from 'clsx'
import { Circle, CircleAlert, CircleCheck, CircleDot, Clock } from 'lucide-react'
import { humanize } from '@/lib/format'

export type Tone = 'ok' | 'wait' | 'bad' | 'info' | 'quiet'

const tones: Record<Tone, { style: string; Icon: typeof Circle }> = {
  ok: { style: 'bg-ok-tint text-ok', Icon: CircleCheck },
  wait: { style: 'bg-wait-tint text-wait', Icon: Clock },
  bad: { style: 'bg-bad-tint text-bad', Icon: CircleAlert },
  info: { style: 'bg-info-tint text-info', Icon: CircleDot },
  quiet: { style: 'bg-quiet-tint text-quiet', Icon: Circle },
}

const statuses: Record<string, [Tone, string?]> = {
  Draft: ['quiet'], Cancelled: ['quiet'], Reversed: ['quiet'], Superseded: ['quiet'], Waiting: ['quiet', 'Not started'], Closed: ['quiet'],
  PendingManager: ['wait', 'With manager'], PendingFinance: ['wait', 'With finance'], RevisionRequired: ['wait', 'Changes requested'],
  PendingApproval: ['wait', 'In approval'], Pending: ['wait'], Returned: ['wait'], CorrectionRequired: ['wait', 'Correction needed'],
  PendingPaymentApproval: ['wait', 'Payment approval'], Suspended: ['wait'],
  Approved: ['ok'], Awarded: ['ok'], Received: ['ok'], Posted: ['ok'], Matched: ['ok'], Paid: ['ok'], Active: ['ok'], Quoted: ['ok'], Current: ['ok', 'Current version'],
  Open: ['info', 'Open for quotes'], Evaluated: ['info'], Issued: ['info'], Acknowledged: ['info'], PartiallyReceived: ['info'], Submitted: ['info'],
  Matching: ['info'], ApprovedForPayment: ['info', 'Ready to pay'], PartiallyPaid: ['info'], Invited: ['info'],
  Rejected: ['bad'], Exception: ['bad', 'Match exception'], Declined: ['bad'],
}

export const statusLabel = (status: string) => statuses[status]?.[1] ?? humanize(status)

export function Badge({ tone, children }: { tone: Tone; children: string }) {
  const { style, Icon } = tones[tone]
  return (
    <span className={clsx('inline-flex items-center gap-1.5 rounded-md px-2 py-0.5 text-[0.8125rem] font-medium whitespace-nowrap', style)}>
      <Icon aria-hidden className="size-3.5 shrink-0" />
      {children}
    </span>
  )
}

export const StatusBadge = ({ status, label }: { status: string; label?: string }) => (
  <Badge tone={statuses[status]?.[0] ?? 'quiet'}>{label ?? statusLabel(status)}</Badge>
)
