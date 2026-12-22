import clsx from 'clsx'
import { Fragment, useEffect, useRef, type ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { useGet } from '@/api/hooks'
import type { OrderDto } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { statusLabel } from './status'

export interface TrailStep {
  stage: 'Request' | 'RFQ' | 'Order' | 'Receipt' | 'Invoice'
  documents: Array<{ id: string; reference: string; status?: string }>
}

const routes = {
  Request: ['/requisitions', 'requisitions.view'], RFQ: ['/rfqs', 'rfqs.view'], Order: ['/purchase-orders', 'orders.view'],
  Receipt: ['/receiving', 'receipts.view'], Invoice: ['/invoices', 'invoices.view'],
} as const

/** The chain of documents behind one purchase, from request to invoice. */
export function Trail({ steps, current }: { steps: TrailStep[]; current: string }) {
  const { can } = useAuth()
  const strip = useRef<HTMLElement>(null)
  useEffect(() => {
    const here = strip.current?.querySelector<HTMLElement>('[data-current]')
    if (here) strip.current!.scrollLeft = here.offsetLeft - strip.current!.offsetLeft - 48
  }, [current])
  const document = (step: TrailStep, d: TrailStep['documents'][number]): ReactNode => {
    const [path, permission] = routes[step.stage]
    const status = d.status ? <span className="text-[0.8125rem] text-muted"> {statusLabel(d.status)}</span> : null
    if (d.id === current) return <span aria-current="page" className="num font-semibold">{d.reference}{status}</span>
    return <span className="num">{can(permission) ? <Link className="link" to={`${path}/${d.id}`}>{d.reference}</Link> : d.reference}{status}</span>
  }
  return (
    <nav ref={strip} aria-label="Related documents" className="panel no-print mb-4 overflow-x-auto">
      <ol className="flex min-w-max items-stretch">
        {steps.map((step, i) => (
          <Fragment key={step.stage}>
            {i > 0 && <li aria-hidden className="my-3 w-px bg-line" />}
            <li data-current={step.documents.some((d) => d.id === current) || undefined} className={clsx('min-w-36 flex-1 px-4 py-2.5', step.documents.some((d) => d.id === current) && 'bg-brand-tint first:rounded-l-panel last:rounded-r-panel')}>
              <p className="text-[0.8125rem] text-muted">{step.stage}</p>
              {step.documents.length === 0 ? <p className="text-muted">Not yet</p> : step.documents.map((d) => <p key={d.id}>{document(step, d)}</p>)}
            </li>
          </Fragment>
        ))}
      </ol>
    </nav>
  )
}

export const orderTrail = (o: OrderDto): TrailStep[] => [
  ...(o.requisitionId ? [{ stage: 'Request' as const, documents: [{ id: o.requisitionId, reference: o.requisitionReference! }] }] : []),
  ...(o.rfqId ? [{ stage: 'RFQ' as const, documents: [{ id: o.rfqId, reference: o.rfqReference! }] }] : []),
  { stage: 'Order', documents: [{ id: o.id, reference: o.reference, status: o.status }] },
  { stage: 'Receipt', documents: o.receipts },
  { stage: 'Invoice', documents: o.invoices },
]

/** For receipts and invoices, which know only their order. */
export function OrderTrail({ orderId, current }: { orderId: string; current: string }) {
  const { can } = useAuth()
  const order = useGet<OrderDto>(can('orders.view') ? `/purchase-orders/${orderId}` : null)
  return order.data ? <Trail steps={orderTrail(order.data)} current={current} /> : null
}
