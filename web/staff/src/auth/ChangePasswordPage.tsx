import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router'
import { api, unwrap } from '../api/client'
import { fieldError } from '../api/errors'
import { ErrorAlert, Field, Notice, PageHeader } from '../ui/controls'
import { useToast } from '../ui/toasts'
import { homeFor } from './roles'
import { sessionStore, useUser } from './session'

/**
 * Change of the own password. A new employee and one whose password the administrator reset get a temporary
 * password by mail and come here first: the rest of the workplace stays closed until the change (FR-03).
 */
export function ChangePasswordPage() {
  const user = useUser()
  const navigate = useNavigate()
  const toast = useToast()
  const [mismatch, setMismatch] = useState(false)

  const change = useMutation({
    mutationFn: (body: { currentPassword: string; newPassword: string }) =>
      unwrap(api.POST('/api/v1/auth/change-password', { body })),
    onSuccess: (session) => {
      sessionStore.set(session)
      toast('Пароль змінено.')
      navigate(homeFor(session.user.role), { replace: true })
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const newPassword = String(form.get('newPassword') ?? '')
    if (newPassword !== form.get('repeat')) {
      setMismatch(true)
      return
    }

    setMismatch(false)
    change.mutate({ currentPassword: String(form.get('currentPassword') ?? ''), newPassword })
  }

  const currentError = fieldError(change.error, 'currentPassword')
  const newError = fieldError(change.error, 'newPassword')
  return (
    <section className="narrow">
      <PageHeader title="Зміна пароля" />
      {user.mustChangePassword ? (
        <Notice tone="warning">Ви увійшли з тимчасовим паролем. Задайте власний, щоб продовжити роботу.</Notice>
      ) : null}
      <form className="card form-stack" onSubmit={submit} noValidate>
        <ErrorAlert error={currentError || newError ? null : change.error} />
        <Field label="Поточний пароль" error={currentError}>
          {(props) => <input {...props} name="currentPassword" type="password" autoComplete="current-password" autoFocus />}
        </Field>
        <Field label="Новий пароль" error={newError} hint="Не менше 10 символів.">
          {(props) => <input {...props} name="newPassword" type="password" autoComplete="new-password" />}
        </Field>
        <Field label="Новий пароль ще раз" error={mismatch ? 'Паролі не збігаються.' : undefined}>
          {(props) => <input {...props} name="repeat" type="password" autoComplete="new-password" />}
        </Field>
        <div className="form-actions">
          <button type="submit" className="btn btn-primary" disabled={change.isPending}>
            Змінити пароль
          </button>
        </div>
      </form>
    </section>
  )
}
