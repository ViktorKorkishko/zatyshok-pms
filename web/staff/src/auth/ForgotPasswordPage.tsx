import { useMutation } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { Link } from 'react-router'
import { api, unwrap } from '../api/client'
import { fieldError } from '../api/errors'
import { ErrorAlert, Field, Notice } from '../ui/controls'

/**
 * The request of a password reset link (UC-03 step 1). The API answers the same for any address, so the page does not
 * tell whether the address has an account; a blocked employee gets no letter and goes to the administrator.
 */
export function ForgotPasswordPage() {
  const request = useMutation({
    mutationFn: (email: string) => unwrap(api.POST('/api/v1/auth/forgot-password', { body: { email } })),
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    request.mutate(String(new FormData(event.currentTarget).get('email') ?? '').trim())
  }

  const emailError = fieldError(request.error, 'email')
  return (
    <main className="login">
      <form className="login-card" onSubmit={submit} noValidate>
        <div className="brand brand-large">
          <span className="brand-mark" aria-hidden="true" />
          Затишок
        </div>
        <h1>Відновлення пароля</h1>
        {request.isSuccess ? (
          <Notice>
            Якщо цю адресу зареєстровано, на неї надіслано лист з посиланням для нового пароля. Посилання діє 1 годину і
            спрацьовує один раз.
          </Notice>
        ) : (
          <>
            <p className="muted small">Вкажіть робочу пошту: на неї прийде лист з посиланням, за яким можна задати новий пароль.</p>
            <ErrorAlert error={emailError ? null : request.error} />
            <Field label="Електронна пошта" error={emailError}>
              {(props) => <input {...props} name="email" type="email" autoComplete="username" autoFocus required />}
            </Field>
            <button type="submit" className="btn btn-primary btn-block" disabled={request.isPending}>
              Надіслати посилання
            </button>
          </>
        )}
        <p className="muted small">
          <Link to="/login">Повернутися до входу</Link>. Заблокований обліковий запис відновлює адміністратор системи.
        </p>
      </form>
    </main>
  )
}
