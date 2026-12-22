import { useQueryClient } from '@tanstack/react-query'
import { useForm } from 'react-hook-form'
import { useNavigate } from 'react-router-dom'
import { api, ApiError } from '@/api/client'
import { useAuth } from '@/auth/auth'
import { Button } from '@/components/button'
import { Field, FormError } from '@/components/field'
import { Notice, PageHeader, Panel } from '@/components/page'
import { useToast } from '@/components/toast'

export default function ChangePasswordPage() {
  const { user } = useAuth()
  const client = useQueryClient()
  const navigate = useNavigate()
  const toast = useToast()
  const { register, handleSubmit, setError, getValues, formState: { errors, isSubmitting } } = useForm({ defaultValues: { currentPassword: '', newPassword: '', repeat: '' } })

  const submit = handleSubmit(async ({ currentPassword, newPassword }) => {
    try {
      await api.post('/auth/change-password', { currentPassword, newPassword })
      await client.invalidateQueries()
      toast.success('Your password was changed. Other devices were signed out.')
      navigate('/')
    } catch (error) {
      if (!(error instanceof ApiError)) throw error
      const fields = Object.entries(error.errors)
      for (const [name, messages] of fields) setError(name as 'newPassword', { message: messages[0] })
      if (fields.length === 0) setError('root', { message: error.message })
    }
  })

  return (
    <div className="max-w-lg">
      <PageHeader title="Change password" />
      {user?.mustChangePassword && <Notice tone="wait" title="Choose your own password first">You signed in with a temporary password. The rest of ProcureFlow opens once you replace it.</Notice>}
      <Panel>
        <form onSubmit={(e) => void submit(e)} noValidate className="space-y-4">
          <FormError message={errors.root?.message} />
          <Field label="Current password" error={errors.currentPassword?.message}>
            {(c) => <input {...c} type="password" autoComplete="current-password" {...register('currentPassword', { required: 'Enter your current password.' })} />}
          </Field>
          <Field label="New password" hint="At least 10 characters, with an upper case letter, a lower case letter and a number." error={errors.newPassword?.message}>
            {(c) => <input {...c} type="password" autoComplete="new-password" {...register('newPassword', { required: 'Enter a new password.', minLength: { value: 10, message: 'Use at least 10 characters.' } })} />}
          </Field>
          <Field label="Repeat the new password" error={errors.repeat?.message}>
            {(c) => <input {...c} type="password" autoComplete="new-password" {...register('repeat', { validate: (v) => v === getValues('newPassword') || 'The two passwords do not match.' })} />}
          </Field>
          <Button type="submit" variant="primary" busy={isSubmitting}>Save password</Button>
        </form>
      </Panel>
    </div>
  )
}
