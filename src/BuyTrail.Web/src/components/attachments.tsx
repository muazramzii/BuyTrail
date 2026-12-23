import { Download, Paperclip, Trash2 } from 'lucide-react'
import { useId, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { api, ApiError, download } from '@/api/client'
import { useGet } from '@/api/hooks'
import type { AttachmentDto, AttachmentList, AttachmentOwner } from '@/api/types'
import { formatBytes, formatDateTime } from '@/lib/format'
import { IconButton } from './button'
import { ConfirmDialog } from './dialog'
import { FormError } from './field'
import { Empty, QueryView } from './states'
import { useToast } from './toast'

const accept = '.pdf,.png,.jpg,.jpeg,.docx,.xlsx'

export function Attachments({ owner, id, empty = 'No files have been added.' }: { owner: AttachmentOwner; id: string; empty?: string }) {
  const files = useGet<AttachmentList>('/attachments', { ownerType: owner, ownerId: id })
  const client = useQueryClient()
  const toast = useToast()
  const input = useId()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [removing, setRemoving] = useState<AttachmentDto | null>(null)

  const run = async (work: () => Promise<unknown>, done?: string) => {
    setBusy(true)
    setError('')
    try {
      await work()
      if (done) toast.success(done)
    } catch (problem) {
      setError(problem instanceof ApiError ? Object.values(problem.errors)[0]?.[0] ?? problem.message : 'The file could not be processed.')
    } finally {
      await client.invalidateQueries({ queryKey: ['/attachments'] })
      setBusy(false)
      setRemoving(null)
    }
  }

  return (
    <QueryView query={files} what="files" rows={2}>
      {({ items, canEdit }) => (
        <div>
          {canEdit && (
            <div className="border-b border-line p-4">
              <label htmlFor={input} className="mb-1 block text-[0.8125rem] font-medium">Add a file</label>
              <input id={input} type="file" accept={accept} disabled={busy}
                className="block w-full max-w-md rounded-control text-quiet file:mr-3 file:min-h-11 file:cursor-pointer file:rounded-control file:border file:border-solid file:border-field file:bg-white file:px-3 file:font-medium file:text-ink hover:file:bg-page md:file:min-h-9"
                onChange={(e) => {
                  const file = e.target.files?.[0]
                  e.target.value = ''
                  if (file) void run(() => api.upload('/attachments', file, { ownerType: owner, ownerId: id }), `${file.name} was added.`)
                }} />
              <p className="mt-1 text-[0.8125rem] text-muted">{busy ? 'Working on your file' : 'PDF, PNG, JPG, Word or Excel, up to 10 MB.'}</p>
            </div>
          )}
          {error && <div className="p-4 pb-0"><FormError message={error} /></div>}
          {items.length === 0 ? <Empty title="No files">{empty}</Empty> : (
            <ul className="divide-y divide-line">
              {items.map((file) => (
                <li key={file.id} className="flex items-center gap-3 px-4 py-2.5">
                  <Paperclip aria-hidden className="size-4 shrink-0 text-muted" />
                  <div className="min-w-0 flex-1">
                    <p className="font-medium [overflow-wrap:anywhere]">{file.fileName}</p>
                    <p className="text-[0.8125rem] text-muted">{formatBytes(file.size)}, added by {file.uploadedBy} on {formatDateTime(file.uploadedAt)}</p>
                  </div>
                  <IconButton label={`Download ${file.fileName}`} onClick={() => void run(() => download(`/attachments/${file.id}/content`))}><Download aria-hidden className="size-4" /></IconButton>
                  {canEdit && <IconButton label={`Delete ${file.fileName}`} onClick={() => setRemoving(file)}><Trash2 aria-hidden className="size-4" /></IconButton>}
                </li>
              ))}
            </ul>
          )}
          <ConfirmDialog open={removing !== null} onClose={() => setRemoving(null)} title="Delete this file?" description={`${removing?.fileName ?? ''} will be removed. This cannot be undone.`}
            action="Delete file" danger busy={busy} onConfirm={() => removing && void run(() => api.delete(`/attachments/${removing.id}`), 'File deleted.')} />
        </div>
      )}
    </QueryView>
  )
}
