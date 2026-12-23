import clsx from 'clsx'
import { LoaderCircle } from 'lucide-react'
import type { ButtonHTMLAttributes, ReactNode } from 'react'
import { Link, type LinkProps } from 'react-router-dom'

type Variant = 'primary' | 'secondary' | 'danger' | 'quiet' | 'row'

const styles: Record<Variant, string> = {
  primary: 'bg-brand text-white hover:bg-brand-dark active:bg-spent',
  secondary: 'border border-field bg-white text-ink hover:border-muted hover:bg-page active:bg-quiet-tint',
  danger: 'bg-bad text-white hover:bg-[#931b12] active:bg-[#7a150e]',
  quiet: 'text-quiet hover:bg-quiet-tint hover:text-ink active:bg-line',
  /** Sits on the text line of a table row. */
  row: 'px-0! text-brand hover:underline active:text-brand-dark md:min-h-6!',
}

const shape = 'inline-flex min-h-11 items-center justify-center gap-2 rounded-control px-3.5 text-[0.875rem] font-medium whitespace-nowrap transition-colors md:min-h-9'
const off = 'disabled:border disabled:border-line disabled:bg-quiet-tint disabled:text-muted'

interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: Variant
  busy?: boolean
  icon?: ReactNode
}

export function Button({ variant = 'secondary', busy, icon, children, className, disabled, type = 'button', ...rest }: ButtonProps) {
  return (
    <button type={type} className={clsx(shape, styles[variant], off, className)} disabled={disabled || busy} aria-busy={busy || undefined} {...rest}>
      {busy ? <LoaderCircle aria-hidden className="size-4 animate-spin" /> : icon}
      {children}
    </button>
  )
}

export function ButtonLink({ variant = 'secondary', icon, className, children, ...rest }: LinkProps & { variant?: Variant; icon?: ReactNode }) {
  return (
    <Link className={clsx(shape, styles[variant], className)} {...rest}>
      {icon}
      {children}
    </Link>
  )
}

export function IconButton({ label, className, children, ...rest }: ButtonHTMLAttributes<HTMLButtonElement> & { label: string }) {
  return (
    <button type="button" aria-label={label} title={label}
      className={clsx('inline-flex size-11 shrink-0 items-center justify-center rounded-control text-quiet transition-colors hover:bg-quiet-tint hover:text-ink active:bg-line disabled:text-field md:size-9', className)} {...rest}>
      {children}
    </button>
  )
}
