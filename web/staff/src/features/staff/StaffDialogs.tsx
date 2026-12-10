import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import { useRoles } from '../../api/lookups'
import type { StaffAccount } from '../../api/types'
import { useUser } from '../../auth/session'
import { ErrorAlert, Field, Notice } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { HotelSelect } from '../../ui/HotelSelect'
import { useToast } from '../../ui/toasts'

interface AccountBody {
  email?: string
  fullName: string
  role: string
  hotelId: string | null
}

/**
 * A new account of an employee or a change of one (UC-10): the name, the role and the hotel. A role of one hotel
 * (reception, housekeeping, manager) needs the hotel; a role of the network may be limited to a hotel or not.
 * The temporary password of a new account goes to the employee by letter, so nobody else sees it.
 */
export function StaffAccountDialog({ account, onClose }: { account?: StaffAccount; onClose: () => void }) {
  const user = useUser()
  const refresh = useRefresh()
  const toast = useToast()
  const roles = useRoles()
  const [acting, setActing] = useState<AccountAction | null>(null)
  const [role, setRole] = useState(account?.role ?? '')
  const [hotelId, setHotelId] = useState(account?.hotelId ?? '')
  const hotelBound = roles.data?.find((r) => r.code === role)?.isHotelBound ?? false

  const save = useMutation({
    mutationFn: (body: AccountBody) =>
      unwrap(
        account
          ? api.PUT('/api/v1/users/{id}', { params: { path: { id: account.id } }, body })
          : api.POST('/api/v1/users', { body }),
      ),
    onSuccess: async (result) => {
      await refresh('staff', 'audit')
      toast(
        account
          ? `Обліковий запис ${result.email} змінено.`
          : `Обліковий запис створено; тимчасовий пароль надіслано на ${result.email}.`,
      )
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    save.mutate({
      ...(account ? {} : { email: String(form.get('email') ?? '').trim() }),
      fullName: String(form.get('fullName') ?? '').trim(),
      role,
      hotelId: hotelId || null,
    })
  }

  const error = (name: string) => fieldError(save.error, name)
  const hasFieldError = ['email', 'fullName', 'role', 'hotelId'].some((name) => error(name))
  return (
    <Dialog title={account ? `Обліковий запис ${account.email}` : 'Новий співробітник'} onClose={onClose}>
      <form className="form-stack" onSubmit={submit}>
        <ErrorAlert error={hasFieldError ? null : save.error} />
        {account ? null : (
          <Field label="Робоча пошта" error={error('email')} hint="Логін і адреса для листа з тимчасовим паролем">
            {(props) => <input {...props} name="email" type="email" required autoComplete="off" />}
          </Field>
        )}
        <Field label="ПІБ" error={error('fullName')}>
          {(props) => <input {...props} name="fullName" maxLength={300} required defaultValue={account?.fullName ?? ''} />}
        </Field>
        <Field label="Роль" error={error('role')}>
          {(props) => (
            <select {...props} value={role} onChange={(event) => setRole(event.target.value)} required>
              <option value="">Оберіть роль</option>
              {roles.data?.map((r) => (
                <option key={r.code} value={r.code}>
                  {r.name}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field
          label="Готель"
          error={error('hotelId')}
          hint={hotelBound ? 'Ця роль працює в одному готелі' : 'Без готелю співробітник бачить усю мережу'}
        >
          {(props) => (
            <HotelSelect
              {...props}
              value={hotelId}
              onChange={setHotelId}
              allLabel={hotelBound ? 'Оберіть готель' : 'Уся мережа'}
              required={hotelBound}
            />
          )}
        </Field>
        {account && (account.role !== role || (account.hotelId ?? '') !== hotelId) ? (
          <Notice tone="warning">Нові роль і готель діятимуть, щойно сесія співробітника оновиться, найпізніше за 15 хвилин.</Notice>
        ) : null}
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-primary" disabled={save.isPending}>
            {account ? 'Зберегти' : 'Створити і надіслати пароль'}
          </button>
        </div>
      </form>
      {account && account.id !== user.id ? (
        <div className="card account-access">
          <span className="field-label">Доступ</span>
          <div className="form-actions">
            <button type="button" className="btn" onClick={() => setActing('reset')}>
              Скинути пароль
            </button>
            <button
              type="button"
              className={account.status === 'Blocked' ? 'btn' : 'btn btn-danger'}
              onClick={() => setActing(account.status === 'Blocked' ? 'unblock' : 'block')}
            >
              {account.status === 'Blocked' ? 'Розблокувати' : 'Заблокувати'}
            </button>
          </div>
        </div>
      ) : null}
      {account && acting ? <AccountActionDialog account={account} action={acting} onClose={() => setActing(null)} onDone={onClose} /> : null}
    </Dialog>
  )
}

type AccountAction = 'block' | 'unblock' | 'reset'

const actionTexts: Record<AccountAction, { title: string; text: string; button: string; done: string }> = {
  block: {
    title: 'Заблокувати обліковий запис?',
    text: 'Співробітник більше не зможе увійти, а його сесії завершаться. Розблокувати можна будь-коли.',
    button: 'Заблокувати',
    done: 'заблоковано',
  },
  unblock: {
    title: 'Розблокувати обліковий запис?',
    text: 'Співробітник знову зможе увійти зі своїм паролем.',
    button: 'Розблокувати',
    done: 'розблоковано',
  },
  reset: {
    title: 'Скинути пароль?',
    text: 'Новий тимчасовий пароль надійде співробітнику листом, сесії завершаться, а після входу пароль треба буде змінити.',
    button: 'Скинути пароль',
    done: 'скинуто пароль; лист у черзі',
  },
}

/** Block, unblock or a new temporary password (UC-10): each is confirmed, since it ends the sessions of the employee. */
function AccountActionDialog({
  account,
  action,
  onClose,
  onDone,
}: {
  account: StaffAccount
  action: AccountAction
  onClose: () => void
  /** Closes the card of the account too: its state has changed. */
  onDone: () => void
}) {
  const refresh = useRefresh()
  const toast = useToast()
  const texts = actionTexts[action]
  const run = useMutation({
    mutationFn: () => {
      const options = { params: { path: { id: account.id } } }
      return unwrap(
        action === 'block'
          ? api.POST('/api/v1/users/{id}/block', options)
          : action === 'unblock'
            ? api.POST('/api/v1/users/{id}/unblock', options)
            : api.POST('/api/v1/users/{id}/reset-password', options),
      )
    },
    onSuccess: async () => {
      await refresh('staff', 'audit')
      toast(`${account.fullName ?? account.email}: ${texts.done}.`)
      onClose()
      onDone()
    },
  })

  return (
    <Dialog title={texts.title} onClose={onClose}>
      <div className="form-stack">
        <ErrorAlert error={run.error} />
        <p>
          <strong>{account.fullName ?? account.email}</strong>, {account.roleName.toLowerCase()}. {texts.text}
        </p>
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose} data-autofocus>
            Ні
          </button>
          <button
            type="button"
            className={action === 'block' ? 'btn btn-danger-fill' : 'btn btn-primary'}
            disabled={run.isPending}
            onClick={() => run.mutate()}
          >
            {texts.button}
          </button>
        </div>
      </div>
    </Dialog>
  )
}
