import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, Navigate, useLocation } from 'react-router'
import { api, unwrap } from '../api/client'
import { ApiError, fieldError } from '../api/errors'
import { ErrorAlert, Field, Notice } from '../ui/controls'
import { homeFor } from './roles'
import { sessionStore, useSession } from './session'

interface LoginState {
  from?: string
}

/** Sign-in of an employee (FR-01). A guest account is refused here: guests use the portal. */
export function LoginPage() {
  const session = useSession()
  const location = useLocation()
  const [endReason] = useState(() => sessionStore.takeEndReason())

  const login = useMutation({
    mutationFn: async ({ email, password }: { email: string; password: string }) => {
      const signedIn = await unwrap(api.POST('/api/v1/auth/login', { body: { email, password } }))
      if (!signedIn.user.isStaff) {
        await api.POST('/api/v1/auth/logout', { body: { refreshToken: signedIn.refreshToken } })
        throw new ApiError(403, {
          detail: 'Цей вхід — для працівників мережі. Гості керують бронюваннями на порталі «Затишку».',
        })
      }

      return signedIn
    },
    // The session makes the page go on to where the employee was going (RequireAuth sends a temporary password
    // to the password change first).
    onSuccess: (signedIn) => sessionStore.set(signedIn),
  })

  if (session) {
    const from = (location.state as LoginState | null)?.from
    return <Navigate to={from ?? homeFor(session.user.role)} replace />
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    login.mutate({ email: String(form.get('email') ?? '').trim(), password: String(form.get('password') ?? '') })
  }

  return (
    <main className="login">
      <form className="login-card" onSubmit={submit} noValidate>
        <div className="brand brand-large">
          <span className="brand-mark" aria-hidden="true" />
          Затишок
        </div>
        <h1>Робоче місце персоналу</h1>
        {endReason === 'expired' ? <Notice tone="warning">Сесія завершилася. Увійдіть знову.</Notice> : null}
        {endReason === 'signedOut' ? <Notice>Ви вийшли з системи.</Notice> : null}
        {endReason === 'passwordReset' ? <Notice>Пароль змінено. Увійдіть з новим паролем.</Notice> : null}
        <ErrorAlert error={fieldError(login.error, 'email') || fieldError(login.error, 'password') ? null : login.error} />
        <Field label="Електронна пошта" error={fieldError(login.error, 'email')}>
          {(props) => <input {...props} name="email" type="email" autoComplete="username" autoFocus required />}
        </Field>
        <Field label="Пароль" error={fieldError(login.error, 'password')}>
          {(props) => <input {...props} name="password" type="password" autoComplete="current-password" required />}
        </Field>
        <button type="submit" className="btn btn-primary btn-block" disabled={login.isPending}>
          {login.isPending ? 'Вхід…' : 'Увійти'}
        </button>
        <p className="muted small">
          <Link to="/forgot-password">Забули пароль?</Link> Немає облікового запису — зверніться до адміністратора системи.
        </p>
      </form>
    </main>
  )
}
