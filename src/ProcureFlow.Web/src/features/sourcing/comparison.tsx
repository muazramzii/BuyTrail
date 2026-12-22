import clsx from 'clsx'
import { Fragment, useState, type ReactNode } from 'react'
import { useCommand, useGet } from '@/api/hooks'
import type { QuoteColumn, RfqComparison, RfqDto } from '@/api/types'
import { Attachments } from '@/components/attachments'
import { Button } from '@/components/button'
import { ConfirmDialog, Dialog } from '@/components/dialog'
import { Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { Badge } from '@/components/status'
import { formatDate, formatMoney, formatQuantity } from '@/lib/format'
import { criteria, WeightsEditor, weightTotal } from './weights'

const days = (value: number) => (value === 1 ? '1 day' : `${value} days`)
const months = (value: number) => (value === 0 ? 'None' : value === 1 ? '1 month' : `${value} months`)

export function Comparison({ rfq }: { rfq: RfqDto }) {
  const query = useGet<RfqComparison>(`/rfqs/${rfq.id}/quotations`)
  return <QueryView query={query} what="quotations" rows={8}>{(data) => <ComparisonTable rfq={rfq} data={data} />}</QueryView>
}

function ComparisonTable({ rfq, data }: { rfq: RfqDto; data: RfqComparison }) {
  const [weights, setWeights] = useState(data.weights)
  const [choice, setChoice] = useState<QuoteColumn | null>(null)
  const [files, setFiles] = useState<QuoteColumn | null>(null)
  const pending = rfq.awards.find((a) => a.status === 'PendingApproval')
  const winner = rfq.awards.find((a) => a.status === 'Approved')?.quotationId ?? pending?.quotationId
  const evaluating = rfq.canManage && !pending && (rfq.status === 'Closed' || rfq.status === 'Evaluated')
  const evaluate = useCommand<RfqComparison>({ success: 'The quotations were scored.' })
  const award = useCommand<RfqDto>({ success: 'The award was sent to the department manager for approval.', onSuccess: () => setChoice(null), onError: () => setChoice(null) })

  if (data.quotes.length === 0) return <Panel title="Quotations"><Empty title="No quotations were received">Cancel this RFQ and start a new one with other suppliers or a later deadline.</Empty></Panel>

  const quotes = data.quotes
  const lowest = Math.min(...quotes.map((q) => q.total))
  const scored = quotes.some((q) => q.score)
  const best = quotes.find((q) => q.score?.rank === 1)
  const row = (label: ReactNode, cell: (q: QuoteColumn) => ReactNode, strong = false) => (
    <tr>
      <th scope="row" className={clsx('sticky left-0 z-[1] border-b border-line bg-white whitespace-normal!', strong && 'font-semibold text-ink!')}>{label}</th>
      {quotes.map((q) => <td key={q.quotationId} className={clsx('num min-w-40', q.quotationId === winner && 'bg-brand-tint', strong && 'font-semibold')}>{cell(q)}</td>)}
    </tr>
  )
  const group = (label: string) => <tr><th scope="colgroup" colSpan={quotes.length + 1} className="bg-page text-ink!"><span className="sticky left-4">{label}</span></th></tr>

  return (
    <Panel title="Quotation comparison" flush note={scored ? 'Best score first. Each criterion scores 0 to 100 against the best offer, then counts by its weight.' : 'Lowest total first. Score the quotations before proposing an award.'}>
      <div className="overflow-x-auto" tabIndex={0} role="region" aria-label="Quotation comparison, scrolls sideways">
        <table className="grid-table">
          <thead>
            <tr>
              <th scope="col" className="sticky left-0 z-[1] min-w-36 bg-white">Supplier</th>
              {quotes.map((q) => (
                <th key={q.quotationId} scope="col" className={clsx('align-top whitespace-normal! text-ink!', q.quotationId === winner && 'bg-brand-tint')}>
                  <span className="block font-semibold">{q.supplierName}</span>
                  <span className="num block font-normal text-quiet">{q.reference}, version {q.versionNo}</span>
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {group('Cost')}
            {data.lines.map((l) => <Fragment key={l.id}>{row(<>{l.description}<span className="block font-normal">{formatQuantity(l.quantity)} {l.unitCode}</span></>, (q) => {
              const line = q.lines.find((x) => x.rfqLineId === l.id)
              return line ? <>{formatMoney(line.netAmount)}<span className="block text-[0.8125rem] text-muted">{formatMoney(line.unitPrice)} each</span></> : 'Not quoted'
            })}</Fragment>)}
            {row('Tax', (q) => formatMoney(q.taxTotal))}
            {row('Shipping', (q) => formatMoney(q.shippingAmount))}
            {row('Total', (q) => <>{formatMoney(q.total)}{q.total === lowest && <span className="block text-[0.8125rem] font-normal text-ok">Lowest total</span>}{q.total > rfq.estimatedTotal && <span className="block text-[0.8125rem] font-normal text-wait">Above the reserved {formatMoney(rfq.estimatedTotal)}</span>}</>, true)}
            {group('Terms')}
            {row('Delivery', (q) => days(q.deliveryDays))}
            {row('Warranty', (q) => months(q.warrantyMonths))}
            {row('Payment terms', (q) => days(q.paymentTermDays))}
            {row('Valid until', (q) => <>{formatDate(q.validUntil)}{q.isExpired && <span className="block font-medium text-bad">Expired, cannot be awarded</span>}</>)}
            {quotes.some((q) => q.terms) && row('Notes', (q) => <span className="block max-w-72 whitespace-pre-line [overflow-wrap:anywhere]">{q.terms ?? 'None'}</span>)}
            {row('Files', (q) => <Button variant="quiet" className="-ml-3.5" aria-label={`Files from ${q.supplierName}`} onClick={() => setFiles(q)}>View files</Button>)}
            {scored && <>
              {group('Scores')}
              {criteria.map(([key, label]) => <Fragment key={key}>{row(`${label} (${data.weights[key]}%)`, (q) => (q.score ? q.score[key].toFixed(2) : 'Not scored'))}</Fragment>)}
              {row('Weighted score', (q) => q.score ? <span className="flex flex-wrap items-center gap-2">{q.score.weighted.toFixed(2)}{q.score.rank === 1 ? <Badge tone="ok">Best score</Badge> : <span className="font-normal text-muted">Rank {q.score.rank}</span>}</span> : 'Not scored', true)}
            </>}
            {evaluating && rfq.status === 'Evaluated' && row('Award', (q) => <Button variant={q.score?.rank === 1 ? 'primary' : 'secondary'} disabled={q.isExpired} aria-label={`Propose ${q.supplierName}`} onClick={() => setChoice(q)}>Propose award</Button>)}
          </tbody>
        </table>
      </div>
      {evaluating && (
        <div className="border-t border-line p-4">
          <div className="max-w-2xl space-y-3">
            <WeightsEditor value={weights} onChange={setWeights} />
            <Button variant={scored ? 'secondary' : 'primary'} busy={evaluate.isPending} disabled={weightTotal(weights) !== 100} onClick={() => evaluate.mutate({ path: `/rfqs/${rfq.id}/evaluate`, body: { weights, rowVersion: rfq.rowVersion } })}>
              {scored ? 'Score again' : 'Score quotations'}
            </Button>
          </div>
        </div>
      )}
      <Dialog open={files !== null} onClose={() => setFiles(null)} title={`Files from ${files?.supplierName ?? ''}`}>
        {files && <Attachments owner="Quotation" id={files.quotationId} empty="This supplier did not attach anything." />}
      </Dialog>
      <ConfirmDialog open={choice !== null} onClose={() => setChoice(null)} title={`Propose ${choice?.supplierName ?? ''}?`} action="Send for approval" reason="required" minimum={10} reasonLabel="Why this supplier?" busy={award.isPending}
        description={choice ? `${formatMoney(choice.total)}. ${best && best.quotationId !== choice.quotationId ? `${best.supplierName} has a better score, so explain why this offer is the right one. ` : ''}The department manager reads your reason and decides.` : ''}
        onConfirm={(reason) => award.mutate({ path: `/rfqs/${rfq.id}/award`, body: { quotationId: choice!.quotationId, reason, rowVersion: rfq.rowVersion } })} />
    </Panel>
  )
}
