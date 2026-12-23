import { Download } from 'lucide-react'
import { useState } from 'react'
import { download } from '@/api/client'
import { useGet, useList } from '@/api/hooks'
import type { AuditEventDto, PagedResultOfAuditEventDto } from '@/api/types'
import { Button } from '@/components/button'
import { DataTable, Pagination } from '@/components/data-table'
import { Dialog } from '@/components/dialog'
import { Checkbox } from '@/components/field'
import { DateFilter, FilterBar, SearchBox, SelectFilter } from '@/components/filters'
import { Facts, PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { actionLabel } from '@/components/timeline'
import { useToast } from '@/components/toast'
import { formatDateTime, humanize } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

const shown = (value: unknown) => (value === null || value === undefined || value === '' ? 'Empty' : typeof value === 'object' ? JSON.stringify(value) : String(value))

function EventDialog({ event, onClose, onTrace }: { event: AuditEventDto; onClose: () => void; onTrace: () => void }) {
  const changes = Object.entries(event.changesJson ? (JSON.parse(event.changesJson) as Record<string, { Before: unknown; After: unknown }>) : {})
  return (
    <Dialog open wide onClose={onClose} title={actionLabel(event.action)}>
      <Facts items={[
        ['Document', event.entityReference || 'None'], ['When', formatDateTime(event.occurredAt)], ['By', event.actorName], ['Type', humanize(event.entityType)],
        event.reason ? ['Reason', event.reason] : null, ['Request ID', <span className="[overflow-wrap:anywhere]">{event.correlationId}</span>],
      ]} />
      <h3 className="mt-5 mb-2 font-semibold">Changes</h3>
      {changes.length === 0 ? <p className="text-muted">No field values were recorded for this event.</p> : (
        <div className="rounded-control border border-line">
          <DataTable caption="Changed fields" rows={changes} rowKey={([field]) => field} columns={[
            { header: 'Field', lead: true, cell: ([field]) => <span className="font-medium">{humanize(field)}</span> },
            { header: 'Before', cell: ([, change]) => <span className="[overflow-wrap:anywhere] text-quiet">{shown(change.Before)}</span> },
            { header: 'After', cell: ([, change]) => <span className="[overflow-wrap:anywhere]">{shown(change.After)}</span> },
          ]} />
        </div>
      )}
      <div className="mt-5 flex flex-wrap justify-end gap-2"><Button onClick={onTrace}>Show everything from this request</Button><Button variant="primary" onClick={onClose}>Done</Button></div>
    </Dialog>
  )
}

export default function Audit() {
  const toast = useToast()
  const list = useListParams(['entityType', 'from', 'to', 'correlationId', 'signIns'])
  const signIns = list.values.signIns === 'true' || !!list.values.correlationId
  const types = useGet<string[]>('/audit-events/entity-types')
  const page = useList<PagedResultOfAuditEventDto>('/audit-events', { ...list.query, signIns })
  const [open, setOpen] = useState<AuditEventDto | null>(null)
  const [busy, setBusy] = useState(false)
  const save = async () => {
    setBusy(true)
    const { search, entityType, from, to } = list.values
    await download('/audit-events/export', { search, entityType, from, to, signIns }).catch((e: Error) => toast.error(e.message))
    setBusy(false)
  }
  return (
    <>
      <PageHeader title="Audit trail" actions={<Button busy={busy} icon={<Download aria-hidden className="size-4" />} onClick={() => void save()}>Export CSV</Button>}>Every change, who made it and why. Entries cannot be edited or removed.</PageHeader>
      <Panel flush>
        <FilterBar list={list}>
          <SearchBox list={list} placeholder="Document or person" />
          <SelectFilter list={list} name="entityType" label="Type" all="All types" options={(types.data ?? []).map((t) => ({ value: t, label: humanize(t) }))} />
          <DateFilter list={list} />
          <Checkbox label="Include sign-ins" checked={signIns} disabled={!!list.values.correlationId} onChange={(e) => list.set({ signIns: e.target.checked ? 'true' : '' })} />
        </FilterBar>
        {list.values.correlationId && <p className="border-b border-line bg-info-tint px-4 py-2 text-info">Showing one request only. Clear the filters to see everything.</p>}
        <QueryView query={page} what="audit entries" rows={10}>
          {(data) => data.items.length === 0 ? <Empty title="No entries match these filters" /> : (
            <>
              <DataTable caption="Audit entries" rows={data.items} rowKey={(e) => e.id} sort={list.values.sort} onSort={(sort) => list.set({ sort: sort === '-occurredAt' ? '' : sort })} columns={[
                { header: 'Action', lead: true, cell: (e) => <><button type="button" className="link text-left" onClick={() => setOpen(e)}>{actionLabel(e.action)}</button><span className="num block text-[0.8125rem] text-muted">{e.entityReference || humanize(e.entityType)}</span></> },
                { header: 'By', cell: (e) => e.actorName },
                { header: 'When', sort: 'occurredAt', cell: (e) => <span className="num whitespace-nowrap">{formatDateTime(e.occurredAt)}</span> },
                { header: 'Reason', cell: (e) => (e.reason ? <span className="line-clamp-2 max-w-96 [overflow-wrap:anywhere]">{e.reason}</span> : <span className="text-muted">None given</span>) },
              ]} />
              <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
            </>
          )}
        </QueryView>
      </Panel>
      {open && <EventDialog event={open} onClose={() => setOpen(null)} onTrace={() => { list.set({ search: '', entityType: '', from: '', to: '', correlationId: open.correlationId }); setOpen(null) }} />}
    </>
  )
}
