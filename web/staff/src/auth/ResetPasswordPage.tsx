import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { api, unwrap } from '../api/client'
import { fieldError } from '../api/errors'
import { ErrorAlert, Field, Notice } from '../ui/controls'
import { sessionStore } from './session'

/**
 * A new password by the link from the letter (UC-03 step 3): /reset-password?token=…. The API ends every session of
 * the user, so this browser forgets its session too, and the sign-in page asks for the new password.
 */
export function ResetPasswordPage() {
  const [params] = useSearchParams()
  const token = params.get('token') ?? ''
  const navigate = useNavigate()
  const [mismatch, setMismatch] = useState(false)

  const reset = useMutation({
    mutationFn: (newPassword: string) => unwrap(api.POST('/api/v1/auth/reset-password', { body: { token, newPassword } })),
    onSuccess: () => {
      sessionStore.clear('passwordReset')
      navigate('/login', { replace: true })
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
    reset.mutate(newPassword)
  }

  const tokenError = fieldError(reset.error, 'token')
  const newError = fieldError(reset.error, 'newPassword')
  return (
    <main className="login">
      <form className="login-card" onSubmit={submit} noValidate>
        <div className="brand brand-large">
          <span className="brand-mark" aria-hidden="true" />
          Затишок
        </div>
        <h1>Новий пароль</h1>
        {!token || tokenError ? (
          <>
            <Notice tone="warning">
              {tokenError ?? 'Посилання неповне. Відкрийте його з листа ще раз або запросіть новий лист.'}
            </Notice>
            <p className="muted small">
              <Link to="/forgot-password">Запросити новий лист</Link>
            </p>
          </>
        ) : (
          <>
            <ErrorAlert error={newError ? null : reset.error} />
            <Field label="Новий пароль" error={newError} hint="Не менше 10 символів.">
              {(props) => <input {...props} name="newPassword" type="password" autoComplete="new-password" autoFocus />}
            </Field>
            <Field label="Новий пароль ще раз" error={mismatch ? 'Паролі не збігаються.' : undefined}>
              {(props) => <input {...props} name="repeat" type="password" autoComplete="new-password" />}
            </Field>
            <button type="submit" className="btn btn-primary btn-block" disabled={reset.isPending}>
              Зберегти пароль
            </button>
          </>
        )}
        <p className="muted small">
          <Link to="/login">Повернутися до входу</Link>
        </p>
      </form>
    </main>
  )
}
