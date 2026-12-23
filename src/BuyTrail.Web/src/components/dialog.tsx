import * as Radix from '@radix-ui/react-dialog'
import clsx from 'clsx'
import { X } from 'lucide-react'
import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { Button, IconButton } from './button'
import { Field } from './field'

interface DialogProps {
  open: boolean
  onClose: () => void
  title: string
  description?: string
  wide?: boolean
  children: ReactNode
}

export function Dialog({ open, onClose, title, description, wide, children }: DialogProps) {
  return (
    <Radix.Root open={open} onOpenChange={(next) => !next && onClose()}>
      <Radix.Portal>
        <Radix.Overlay className="fixed inset-0 z-40 bg-navy/45" />
        <Radix.Content aria-describedby={description ? undefined : ''}
          onPointerDownOutside={(e) => { if ((e.target as Element).closest('[aria-live]')) e.preventDefault() }}
          className={clsx('fixed inset-x-3 top-1/2 z-50 mx-auto max-h-[calc(100dvh-1.5rem)] -translate-y-1/2 overflow-y-auto rounded-panel bg-white p-5 shadow-xl', wide ? 'max-w-2xl' : 'max-w-md')}>
          <div className="mb-3 flex items-start justify-between gap-4">
            <Radix.Title className="text-lg font-semibold">{title}</Radix.Title>
            <Radix.Close asChild>
              <IconButton label="Close" className="-mt-2 -mr-2"><X aria-hidden className="size-4" /></IconButton>
            </Radix.Close>
          </div>
          {description && <Radix.Description className="mb-4 text-quiet">{description}</Radix.Description>}
          {children}
        </Radix.Content>
      </Radix.Portal>
    </Radix.Root>
  )
}

interface ConfirmProps {
  open: boolean
  onClose: () => void
  onConfirm: (reason: string) => void
  title: string
  description?: string
  action: string
  danger?: boolean
  busy?: boolean
  /** Asks for a reason. "required" blocks the action until one is given. */
  reason?: 'required' | 'optional'
  reasonLabel?: string
  minimum?: number
  children?: ReactNode
}

export function ConfirmDialog({ open, onClose, onConfirm, title, description, action, danger, busy, reason, reasonLabel = 'Reason', minimum = 1, children }: ConfirmProps) {
  const [text, setText] = useState('')
  const [error, setError] = useState('')
  useEffect(() => {
    if (open) {
      setText('')
      setError('')
    }
  }, [open])

  const submit = (event: FormEvent) => {
    event.preventDefault()
    const value = text.trim()
    if (reason === 'required' && value.length < minimum) {
      setError(minimum > 1 ? `Give a reason of at least ${minimum} characters.` : 'Give a reason.')
      return
    }
    onConfirm(value)
  }

  return (
    <Dialog open={open} onClose={onClose} title={title} description={description}>
      <form onSubmit={submit} noValidate className="space-y-4">
        {children}
        {reason && (
          <Field label={reasonLabel} optional={reason === 'optional'} error={error}>
            {(control) => <textarea {...control} rows={3} maxLength={1000} value={text} onChange={(e) => { setText(e.target.value); setError('') }} />}
          </Field>
        )}
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button onClick={onClose}>Go back</Button>
          <Button type="submit" variant={danger ? 'danger' : 'primary'} busy={busy}>{action}</Button>
        </div>
      </form>
    </Dialog>
  )
}
