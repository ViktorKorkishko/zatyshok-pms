import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { api, unwrap } from '../../api/client'
import { useHotels, useRoles } from '../../api/lookups'
import type { StaffAccount, UserStatus } from '../../api/types'
import { useUser } from '../../auth/session'
import { formatDateTime, formatTime, userStatusNames } from '../../format'
import { Badge, Empty, ErrorAlert, Field, Loading, PageHeader, Pager, type Tone } from '../../ui/controls'
import { HotelSelect } from '../../ui/HotelSelect'
import { StaffAccountDialog } from './StaffDialogs'

const statusTones: Record<UserStatus, Tone> = { Active: 'success', Blocked: 'danger', PendingConfirmation: 'muted' }

/**
 * Accounts of the employees for the administrator (UC-10, FR-03): who works where in which role, who is blocked or
 * has not changed the temporary password yet.
 */
export function StaffPage() {
  const user = useUser()
  const hotels = useHotels()
  const roles = useRoles()
  const [params, setParams] = useSearchParams()
  const search = params.get('q') ?? ''
  const role = params.get('role') ?? ''
  const hotelId = params.get('hotel') ?? ''
  const status = (params.get('status') ?? '') as UserStatus | ''
  const page = Number(params.get('page') ?? 1)
  const [editing, setEditing] = useState<StaffAccount | 'new' | null>(null)

  const accounts = useQuery({
    queryKey: ['staff', 'list', { search, role, hotelId, status, page }],
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/users', {
          params: {
            query: {
              search: search.trim() || undefined,
              role: role || undefined,
              hotelId: hotelId || undefined,
              status: status || undefined,
              page,
              pageSize: 25,
            },
          },
        }),
      ),
    placeholderData: keepPreviousData,
  })

  function update(changes: Record<string, string>) {
    const next = new URLSearchParams(params)
    Object.entries(changes).forEach(([key, value]) => (value ? next.set(key, value) : next.delete(key)))
    if (!('page' in changes)) {
      next.delete('page')
    }

    setParams(next, { replace: true })
  }

  const hotelName = (id: string | null) => (id ? (hotels.data?.find((h) => h.id === id)?.name ?? '…') : 'Уся мережа')
  const lockedOut = (account: StaffAccount) =>
    account.lockoutEndUtc !== null && new Date(account.lockoutEndUtc) > new Date()
  return (
    <section>
      <PageHeader title="Персонал">
        <button type="button" className="btn btn-primary" onClick={() => setEditing('new')}>
          Новий співробітник
        </button>
      </PageHeader>
      <div className="filters">
        <Field label="Пошук">
          {(props) => (
            <input
              {...props}
              type="search"
              data-search
              placeholder="Початок пошти або ПІБ"
              value={search}
              onChange={(event) => update({ q: event.target.value })}
            />
          )}
        </Field>
        <Field label="Роль">
          {(props) => (
            <select {...props} value={role} onChange={(event) => update({ role: event.target.value })}>
              <option value="">Усі</option>
              {roles.data?.map((r) => (
                <option key={r.code} value={r.code}>
                  {r.name}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Готель">
          {(props) => <HotelSelect {...props} value={hotelId} onChange={(hotel) => update({ hotel })} allLabel="Усі" />}
        </Field>
        <Field label="Стан">
          {(props) => (
            <select {...props} value={status} onChange={(event) => update({ status: event.target.value })}>
              <option value="">Усі</option>
              <option value="Active">{userStatusNames.Active}</option>
              <option value="Blocked">{userStatusNames.Blocked}</option>
            </select>
          )}
        </Field>
      </div>
      {accounts.isPending ? <Loading /> : null}
      <ErrorAlert error={accounts.error} />
      {accounts.data && accounts.data.items.length === 0 ? <Empty>Співробітників не знайдено.</Empty> : null}
      {accounts.data && accounts.data.items.length > 0 ? (
        <>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Співробітник</th>
                  <th>Роль</th>
                  <th>Готель</th>
                  <th>Стан</th>
                  <th>Останній вхід</th>
                  <th aria-label="Дії" />
                </tr>
              </thead>
              <tbody>
                {accounts.data.items.map((account) => {
                  return (
                    <tr key={account.id}>
                      <td>
                        {account.fullName ?? '—'}
                        {account.id === user.id ? (
                          <>
                            {' '}
                            <span className="muted small">(ви)</span>
                          </>
                        ) : null}
                        <div className="muted small">{account.email}</div>
                      </td>
                      <td>{account.roleName}</td>
                      <td>{hotelName(account.hotelId)}</td>
                      <td>
                        <Badge tone={statusTones[account.status]}>{userStatusNames[account.status]}</Badge>
                        {account.mustChangePassword ? <div className="muted small">тимчасовий пароль</div> : null}
                        {lockedOut(account) ? (
                          <div className="text-danger small">вхід заблоковано до {formatTime(account.lockoutEndUtc)}</div>
                        ) : null}
                      </td>
                      <td className="nowrap">{formatDateTime(account.lastLoginAtUtc)}</td>
                      <td className="actions-cell">
                        <button type="button" className="btn btn-small" onClick={() => setEditing(account)}>
                          Змінити
                        </button>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
          <Pager
            page={accounts.data.page}
            totalPages={accounts.data.totalPages}
            totalCount={accounts.data.totalCount}
            onPage={(next) => update({ page: String(next) })}
          />
        </>
      ) : null}
      {editing ? (
        <StaffAccountDialog account={editing === 'new' ? undefined : editing} onClose={() => setEditing(null)} />
      ) : null}
    </section>
  )
}
