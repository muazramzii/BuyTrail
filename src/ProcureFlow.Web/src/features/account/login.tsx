import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { Navigate, useLocation, useNavigate } from 'react-router-dom'
import { api, ApiError } from '@/api/client'
import type { DemoAccount } from '@/api/types'
import { useAuth } from '@/auth/auth'
import { Button } from '@/components/button'
import { Field, FormError } from '@/components/field'
import { useTitle } from '@/components/page'

const stages = [
  ['Request', 'A department asks, the manager and finance approve, and the budget is reserved.'],
  ['Order', 'Suppliers quote in sealed bids. The approved award becomes a purchase order.'],
  ['Receive', 'Only goods that were accepted on arrival can be billed.'],
  ['Pay', 'The invoice is matched to the order and the receipt before anyone can pay it.'],
]

export function LoginPage() {
  useTitle('Sign in')
  const { user, signIn } = useAuth()
  const navigate = useNavigate()
  const from = (useLocation().state as { from?: string } | null)?.from ?? '/'
  const [failure, setFailure] = useState('')
  const { register, handleSubmit, setValue, setFocus, formState } = useForm({ defaultValues: { email: '', password: '' } })
  // Mapped by the server only in development, so production builds never show this list.
  const demo = useQuery({ queryKey: ['/auth/demo-accounts'], queryFn: () => api.get<DemoAccount[]>('/auth/demo-accounts').catch(() => []), staleTime: Infinity })

  if (user) return <Navigate to={user.mustChangePassword ? '/change-password' : from} replace />

  const submit = handleSubmit(async ({ email, password }) => {
    setFailure('')
    try {
      await signIn(email.trim(), password)
      navigate(from, { replace: true })
    } catch (error) {
      setFailure(error instanceof ApiError ? error.message : 'Sign in did not finish. Try again.')
      setValue('password', '')
      setFocus('password')
    }
  })

  return (
    <main className="grid min-h-dvh lg:grid-cols-[minmax(0,5fr)_minmax(0,6fr)]">
      <section className="hidden flex-col justify-between bg-navy px-12 py-10 text-navy-text lg:flex">
        <p className="flex items-center gap-2.5 text-base font-semibold text-white">
          <span aria-hidden className="flex size-8 items-center justify-center rounded-control bg-brand text-[0.8125rem] font-bold">PF</span>ProcureFlow
        </p>
        <div className="max-w-md">
          <h2 className="text-2xl font-semibold tracking-tight text-balance text-white">Every ringgit traced from request to payment</h2>
          <ol className="mt-8">
            {stages.map(([name, text], i) => (
              <li key={name} className="grid grid-cols-[5.5rem_1fr] border-t border-navy-raised py-3.5">
                <span className="font-medium text-white">{name}</span>
                <span>{text}</span>
                {i === stages.length - 1 && <span aria-hidden className="col-span-2 mt-3.5 border-t border-navy-raised" />}
              </li>
            ))}
          </ol>
        </div>
        <p className="text-[0.8125rem] text-navy-label">Internal system. Activity is recorded in the audit trail.</p>
      </section>

      <section className="flex flex-col justify-center px-5 py-10 sm:px-10 lg:px-16">
        <div className="mx-auto w-full max-w-sm">
          <h1 className="text-2xl font-semibold tracking-tight">Sign in to ProcureFlow</h1>
          <p className="mt-1 text-quiet">Use your work or supplier account.</p>
          <form onSubmit={(e) => void submit(e)} noValidate className="mt-6 space-y-4">
            <FormError message={failure} />
            <Field label="Email" error={formState.errors.email?.message}>
              {(c) => <input {...c} type="email" autoComplete="username" placeholder="name@company.com" {...register('email', { required: 'Enter your email address.' })} />}
            </Field>
            <Field label="Password" error={formState.errors.password?.message}>
              {(c) => <input {...c} type="password" autoComplete="current-password" {...register('password', { required: 'Enter your password.' })} />}
            </Field>
            <Button type="submit" variant="primary" className="w-full" busy={formState.isSubmitting}>Sign in</Button>
          </form>
          {demo.data && demo.data.length > 0 && (
            <details className="panel mt-6 bg-white">
              <summary className="flex min-h-11 items-center px-4 font-medium hover:bg-page active:bg-quiet-tint">Demo accounts (development only)</summary>
              <p className="border-t border-line px-4 py-2.5 text-[0.8125rem] text-muted">Choose an account to fill in its email. They share one password, set by Seed__DemoPassword or saved in App_Data/demo-credentials.json.</p>
              <ul className="max-h-72 divide-y divide-line overflow-y-auto border-t border-line">
                {demo.data.map((account) => (
                  <li key={account.email}>
                    <button type="button" className="block w-full px-4 py-2 text-left hover:bg-page active:bg-quiet-tint" onClick={() => { setValue('email', account.email); setFocus('password') }}>
                      <span className="block font-medium">{account.role}</span>
                      <span className="block text-[0.8125rem] text-muted [overflow-wrap:anywhere]">{account.email}</span>
                    </button>
                  </li>
                ))}
              </ul>
            </details>
          )}
        </div>
      </section>
    </main>
  )
}
