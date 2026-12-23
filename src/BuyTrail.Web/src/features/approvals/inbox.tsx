import clsx from 'clsx'
import { ArrowLeft } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useCommand, useGet, useList } from '@/api/hooks'
import type { ApprovalDetail, BudgetImpact, PagedResultOfApprovalListItem } from '@/api/types'
import { Button, ButtonLink } from '@/components/button'
import { Pagination } from '@/components/data-table'
import { ConfirmDialog } from '@/components/dialog'
import { FilterBar, SearchBox, SelectFilter } from '@/components/filters'
import { Facts, Notice, PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { StatusBadge } from '@/components/status'
import { approvalEntries, Timeline } from '@/components/timeline'
import { formatAge, formatDateTime, formatMoney } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

const types: Record<string, string> = {
  Requisition: 'Purchase request', Award: 'Supplier award', PurchaseOrder: 'Purchase order', PurchaseOrderAmendment: 'Order amendment', Payment: 'Payment',
}

function Impact({ budget }: { budget: BudgetImpact }) {
  const rows: Array<[string, number]> = [['Allocated', budget.allocated], ['Reserved', budget.reserved], ['Committed', budget.committed], ['Spent', budget.spent], ['Available now', budget.available]]
  return (
    <section className="border-t border-line p-4">
      <h3 className="mb-2 font-semibold">Budget impact, FY{budget.fiscalYear} {budget.departmentName}, {budget.categoryName}</h3>
      <dl className="num max-w-sm space-y-1">
        {rows.map(([label, value]) => <div key={label} className="flex justify-between gap-4"><dt className="text-muted">{label}</dt><dd>{formatMoney(value)}</dd></div>)}
        {budget.change !== 0 && <div className="flex justify-between gap-4"><dt className="text-muted">{budget.change > 0 ? 'This approval takes' : 'This approval returns'}</dt><dd>{formatMoney(Math.abs(budget.change))}</dd></div>}
        <div className="flex justify-between gap-4 border-t border-ink pt-1 font-semibold"><dt>Available after</dt><dd className={clsx(!budget.isSufficient && 'text-bad')}>{formatMoney(budget.availableAfter)}</dd></div>
      </dl>
      {!budget.isSufficient && <p className="mt-2 font-medium text-bad">There is not enough budget. The approval will be refused until funds are added or the amount is reduced.</p>}
    </section>
  )
}

type Kind = 'approve' | 'return' | 'reject'
const decisions: Record<Kind, { title: string; action: string; text: string; done: string }> = {
  approve: { title: 'Approve this document?', action: 'Approve', text: 'Your name and the time are recorded with the decision.', done: 'approved' },
  return: { title: 'Send it back for changes?', action: 'Send back', text: 'The requester sees your reason and can submit again.', done: 'sent back' },
  reject: { title: 'Reject this document?', action: 'Reject', text: 'This ends the approval. The requester sees your reason.', done: 'rejected' },
}

function Detail({ id, onDone, onBack }: { id: string; onDone: () => void; onBack: () => void }) {
  const query = useGet<ApprovalDetail>(`/approvals/${id}`)
  const [kind, setKind] = useState<Kind | null>(null)
  const command = useCommand({ success: () => `${query.data?.documentReference} was ${decisions[kind!].done}.`, onSuccess: () => { setKind(null); onDone() }, onError: () => setKind(null) })
  return (
    <Panel flush className="min-w-0">
      <Button variant="quiet" className="m-1 md:hidden" icon={<ArrowLeft aria-hidden className="size-4" />} onClick={onBack}>All approvals</Button>
      <QueryView query={query} what="approval" rows={8}>
        {(a) => (
          <>
            <div className="p-4">
              <div className="flex flex-wrap items-start justify-between gap-x-6 gap-y-2">
                <div className="min-w-0">
                  <p className="text-quiet">{types[a.documentType]} <Link to={a.link} className="link num">{a.documentReference}</Link></p>
                  <h2 className="text-lg font-semibold [overflow-wrap:anywhere]">{a.title}</h2>
                </div>
                <p className="num text-xl font-semibold tracking-tight">{formatMoney(a.amount)}</p>
              </div>
              <div className="mt-3">
                <Facts columns={3} items={[
                  ['Requested by', a.requesterName ?? a.requestedBy], a.departmentName ? ['Department', a.departmentName] : null,
                  a.status === 'Pending' ? ['Waiting for', a.pendingSince ? formatAge(a.pendingSince) : 'Not set'] : ['Outcome', <StatusBadge status={a.status} />],
                ]} />
              </div>
              {a.justification && <div className="mt-4 border-t border-line pt-3"><Facts columns={1} items={[[a.documentType === 'Requisition' ? 'Why it is needed' : 'Reason given', <span className="block max-w-prose">{a.justification}</span>]]} /></div>}
            </div>
            {a.budget && <Impact budget={a.budget} />}
            <section className="border-t border-line p-4">
              <h3 className="mb-3 font-semibold">Approval steps</h3>
              <Timeline entries={[{ title: 'Sent for approval', state: 'done', by: a.requestedBy, at: a.createdAt }, ...approvalEntries(a as never)]} />
            </section>
            {a.canDecide ? (
              <div data-action-bar className="sticky bottom-0 flex flex-wrap items-center gap-2 rounded-b-panel border-t border-line bg-white p-4">
                <Button variant="primary" onClick={() => setKind('approve')}>Approve</Button>
                <Button onClick={() => setKind('return')}>Send back</Button>
                <Button variant="quiet" className="text-bad!" onClick={() => setKind('reject')}>Reject</Button>
                <ButtonLink to={a.link} variant="quiet" className="sm:ml-auto">Open the full document</ButtonLink>
              </div>
            ) : <div className="p-4 pt-0"><Notice tone="info" title="You cannot decide on this one">{a.denyReason}</Notice></div>}
            {kind && (
              <ConfirmDialog open onClose={() => setKind(null)} title={decisions[kind].title} action={decisions[kind].action} danger={kind === 'reject'} busy={command.isPending}
                description={`${a.documentReference}, ${formatMoney(a.amount)}. ${decisions[kind].text}`} reason={kind === 'approve' ? 'optional' : 'required'} minimum={5}
                reasonLabel={kind === 'approve' ? 'Comment' : 'Reason'}
                onConfirm={(reason) => command.mutate({ path: `/approvals/${a.id}/${kind}`, body: { rowVersion: a.rowVersion, reason: reason || null } })} />
            )}
          </>
        )}
      </QueryView>
    </Panel>
  )
}

export default function Approvals() {
  const list = useListParams(['type', 'id'])
  const { id: chosen, ...filters } = { id: '', ...list.query }
  const page = useList<PagedResultOfApprovalListItem>('/approvals/inbox', filters)
  const open = (id: string) => list.set({ id, page: list.values.page ?? '' })
  const selected = chosen || page.data?.items[0]?.id
  const filtered = !!(list.values.search || list.values.type)

  return (
    <>
      <PageHeader title="Approvals">Documents waiting for your decision, oldest first.</PageHeader>
      <div className="grid items-start gap-5 md:grid-cols-[minmax(17rem,2fr)_minmax(0,3fr)]">
        <Panel flush className={clsx(chosen && 'hidden md:block')}>
          <FilterBar list={{ ...list, filtered, clear: () => list.set({ search: '', type: '' }) }}>
            <SearchBox list={list} placeholder="Number, title or requester" />
            <SelectFilter list={list} name="type" label="Document" all="All documents" options={Object.entries(types).map(([value, label]) => ({ value, label }))} />
          </FilterBar>
          <QueryView query={page} what="approvals" rows={6}>
            {(data) => data.items.length === 0 ? <Empty title={filtered ? 'Nothing matches these filters' : 'Nothing is waiting for you'}>{filtered ? undefined : 'New documents appear here when they reach your step.'}</Empty> : (
              <>
                <ul className="divide-y divide-line">
                  {data.items.map((a) => (
                    <li key={a.id}>
                      <button type="button" aria-current={a.id === selected || undefined} onClick={() => open(a.id)}
                        className={clsx('block w-full px-4 py-3 text-left hover:bg-page active:bg-quiet-tint', a.id === selected && 'md:bg-brand-tint')}>
                        <span className="flex justify-between gap-3"><span className="num font-medium">{a.documentReference}</span><span className="num font-medium">{formatMoney(a.amount)}</span></span>
                        <span className="block [overflow-wrap:anywhere]">{a.title}</span>
                        <span className="flex justify-between gap-3 text-[0.8125rem] text-quiet"><span>{types[a.documentType]}, {a.requestedBy}</span>
                          {a.pendingSince && <span className="shrink-0" title={formatDateTime(a.pendingSince)}>{formatAge(a.pendingSince)}</span>}</span>
                      </button>
                    </li>
                  ))}
                </ul>
                <Pagination {...data} onPage={(p) => list.set({ page: String(p), id: '' })} />
              </>
            )}
          </QueryView>
        </Panel>
        <div className={clsx('min-w-0', !chosen && 'hidden md:block')}>
          {selected ? <Detail key={selected} id={selected} onDone={() => list.set({ id: '' })} onBack={() => list.set({ id: '' })} /> : page.data && <Panel><Empty title="No approval selected" /></Panel>}
        </div>
      </div>
    </>
  )
}
