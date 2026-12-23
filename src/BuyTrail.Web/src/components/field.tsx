import clsx from 'clsx'
import { useId, type ReactNode } from 'react'

export interface ControlProps {
  id: string
  className: string
  'aria-invalid'?: true
  'aria-describedby'?: string
}

interface FieldProps {
  label: string
  hint?: string
  error?: string
  optional?: boolean
  hideLabel?: boolean
  className?: string
  children: (control: ControlProps) => ReactNode
}

export function Field({ label, hint, error, optional, hideLabel, className, children }: FieldProps) {
  const id = useId()
  const described = [hint && `${id}-hint`, error && `${id}-error`].filter(Boolean).join(' ')
  return (
    <div className={clsx('min-w-0', className)}>
      <label htmlFor={id} className={clsx(hideLabel ? 'sr-only' : 'mb-1 block text-[0.8125rem] font-medium')}>
        {label}
        {optional && <span className="font-normal text-muted"> (optional)</span>}
      </label>
      {children({ id, className: 'control', 'aria-invalid': error ? true : undefined, 'aria-describedby': described || undefined })}
      {hint && <p id={`${id}-hint`} className="mt-1 text-[0.8125rem] text-muted">{hint}</p>}
      {error && <p id={`${id}-error`} className="mt-1 text-[0.8125rem] text-bad">{error}</p>}
    </div>
  )
}

export function Checkbox({ label, hint, ...rest }: { label: string; hint?: string } & React.InputHTMLAttributes<HTMLInputElement>) {
  const id = useId()
  return (
    <div className="flex min-h-11 items-start gap-2.5 py-2.5 md:min-h-9 md:py-1.5">
      <input id={id} type="checkbox" className="mt-0.5 size-4 shrink-0 accent-brand" {...rest} />
      <label htmlFor={id} className="min-w-0">
        {label}
        {hint && <span className="block text-[0.8125rem] text-muted">{hint}</span>}
      </label>
    </div>
  )
}

/** Shown above a form when the server refuses it. */
export function FormError({ message }: { message?: string | null }) {
  return message ? <p role="alert" className="rounded-control bg-bad-tint px-3 py-2 text-bad">{message}</p> : null
}
