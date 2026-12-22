import { Link } from 'react-router-dom'
import { useList } from '@/api/hooks'
import type { PagedResultOfPortalInvitationItem, PortalInvitation, PortalInvitationItem } from '@/api/types'
import { DataTable, Pagination } from '@/components/data-table'
import { FilterBar, SearchBox } from '@/components/filters'
import { PageHeader, Panel } from '@/components/page'
import { Empty, QueryView } from '@/components/states'
import { Badge, type Tone } from '@/components/status'
import { FilterTabs } from '@/components/tabs'
import { formatDateTime, formatMoney } from '@/lib/format'
import { useListParams } from '@/lib/use-list-params'

/** What the supplier needs to know, rather than the internal RFQ status. */
export function outcomeOf(i: Pick<PortalInvitationItem | PortalInvitation, 'outcome' | 'invitationStatus' | 'deadline'>): [Tone, string] {
  if (i.outcome === 'Won') return ['ok', 'Awarded to you']
  if (i.outcome === 'NotSelected') return ['quiet', 'Not selected']
  if (i.outcome === 'Cancelled') return ['quiet', 'Cancelled']
  if (i.invitationStatus === 'Declined') return ['quiet', 'You declined']
  if (i.outcome === 'UnderReview' || (i.deadline && new Date(i.deadline) < new Date())) return i.invitationStatus === 'Quoted' ? ['info', 'Under review'] : ['quiet', 'Closed']
  return i.invitationStatus === 'Quoted' ? ['ok', 'Quote submitted'] : ['wait', 'Quote needed']
}

const tabs = [{ value: '', label: 'All' }, { value: 'Open', label: 'Open' }, { value: 'Closed,Evaluated', label: 'Under review' }, { value: 'Awarded', label: 'Decided' }]

export default function Invitations() {
  const list = useListParams()
  const page = useList<PagedResultOfPortalInvitationItem>('/portal/invitations', list.query)
  return (
    <>
      <PageHeader title="Quote invitations" />
      <Panel flush>
        <FilterTabs label="Status" options={tabs} value={list.values.status ?? ''} onChange={(status) => list.set({ status })} />
        <FilterBar list={list}><SearchBox list={list} placeholder="Number or title" /></FilterBar>
        <QueryView query={page} what="invitations">
          {(data) => data.items.length === 0 ? <Empty title={list.filtered ? 'No invitations match' : 'No invitations yet'}>{list.filtered ? undefined : 'You are notified here when procurement invites you to quote.'}</Empty> : (
            <>
              <DataTable caption="Quote invitations" rows={data.items} rowKey={(i) => i.rfqId} columns={[
                { header: 'RFQ', lead: true, cell: (i) => <><Link className="link num" to={`/portal/invitations/${i.rfqId}`}>{i.reference}</Link><span className="block [overflow-wrap:anywhere]">{i.title}</span></> },
                { header: 'Quote by', cell: (i) => <span className="num">{formatDateTime(i.deadline)}</span> },
                { header: 'Your quote', align: 'right', cell: (i) => (i.quotedTotal === null ? <span className="text-muted">None</span> : formatMoney(i.quotedTotal)) },
                { header: 'Outcome', cell: (i) => { const [tone, label] = outcomeOf(i); return <Badge tone={tone}>{label}</Badge> } },
              ]} />
              <Pagination {...data} onPage={(p) => list.set({ page: String(p) })} />
            </>
          )}
        </QueryView>
      </Panel>
    </>
  )
}
