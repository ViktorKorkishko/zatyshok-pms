import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useSearchParams } from 'react-router'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useHotels } from '../../api/lookups'
import type { AuditAction, AuditEntry } from '../../api/types'
import { useUser } from '../../auth/session'
import { addDays, auditActionNames, formatDateTime, plural, todayIso } from '../../format'
import { Badge, Empty, ErrorAlert, Field, Loading, PageHeader, Pager, type Tone } from '../../ui/controls'
import { HotelSelect } from '../../ui/HotelSelect'

const entityTypeNames: Record<string, string> = {
  Booking: 'Бронювання',
  Room: 'Номер',
  User: 'Обліковий запис',
  HousekeepingTask: 'Завдання на прибирання',
  Invoice: 'Рахунок',
  InvoiceItem: 'Позиція рахунку',
  Payment: 'Платіж',
}

const actionTones: Record<AuditAction, Tone> = {
  Create: 'success',
  Update: 'info',
  Delete: 'danger',
  StatusChange: 'info',
  Login: 'neutral',
  LoginFailed: 'warning',
  Lockout: 'danger',
  PasswordChange: 'neutral',
}

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

function show(value: unknown): string {
  if (value === null || value === undefined) {
    return '—'
  }

  if (typeof value === 'string') {
    // Ids are long and say little to a person: the start is enough to tell them apart.
    return uuid.test(value) ? `${value.slice(0, 8)}…` : value
  }

  return typeof value === 'object' ? JSON.stringify(value) : String(value)
}

/** Changed fields as «Поле: старе → нове»; a created entity has no old values. Personal data comes masked. */
function Changes({ changes }: { changes: unknown }) {
  if (!changes || typeof changes !== 'object') {
    return <span className="muted">—</span>
  }

  const lines = Object.entries(changes as Record<string, unknown>).map(([field, value]) => {
    const [before, after] = Array.isArray(value) && value.length === 2 ? value : [undefined, value]
    return (
      <li key={field}>
        <span className="muted">{field}:</span> {before === null || before === undefined ? '' : `${show(before)} → `}
        {show(after)}
      </li>
    )
  })
  if (lines.length <= 3) {
    return <ul className="changes">{lines}</ul>
  }

  return (
    <details>
      <summary>
        {lines.length} {plural(lines.length, 'поле', 'поля', 'полів')}
      </summary>
      <ul className="changes">{lines}</ul>
    </details>
  )
}

/**
 * The audit log (FR-04, NFR-10): who did what and when, with the changed fields. The administrator sees the network,
 * the manager the own hotel. A click on a person or an entity narrows the log to them.
 */
export function AuditPage() {
  const user = useUser()
  const hotels = useHotels()
  const [params, setParams] = useSearchParams()
  const from = params.get('from') ?? addDays(todayIso(), -6)
  const to = params.get('to') ?? todayIso()
  const action = (params.get('action') ?? '') as AuditAction | ''
  const entityType = params.get('entity') ?? ''
  const entityId = params.get('entityId') ?? ''
  const userId = params.get('user') ?? ''
  const userName = params.get('userName') ?? ''
  const hotelId = user.hotelId ? '' : (params.get('hotel') ?? '')
  const page = Number(params.get('page') ?? 1)

  const entries = useQuery({
    queryKey: ['audit', { from, to, action, entityType, entityId, userId, hotelId, page }],
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/audit-logs', {
          params: {
            query: {
              // The days of the computer: from the midnight of the first to the midnight after the last.
              from: new Date(`${from}T00:00`).toISOString(),
              to: new Date(`${addDays(to, 1)}T00:00`).toISOString(),
              action: action || undefined,
              entityType: entityType || undefined,
              entityId: entityId || undefined,
              userId: userId || undefined,
              hotelId: hotelId || undefined,
              page,
              pageSize: 50,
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

  const hotelName = (id: string | null) => (id ? (hotels.data?.find((h) => h.id === id)?.name ?? '') : 'мережа')
  const fromError = fieldError(entries.error, 'from')
  const toError = fieldError(entries.error, 'to')
  return (
    <section>
      <PageHeader title="Журнал аудиту" />
      <div className="filters">
        <Field label="З дня" error={fromError}>
          {(props) => <input {...props} type="date" value={from} onChange={(event) => update({ from: event.target.value })} />}
        </Field>
        <Field label="По день" error={toError}>
          {(props) => <input {...props} type="date" value={to} onChange={(event) => update({ to: event.target.value })} />}
        </Field>
        <Field label="Дія">
          {(props) => (
            <select {...props} value={action} onChange={(event) => update({ action: event.target.value })}>
              <option value="">Усі</option>
              {Object.entries(auditActionNames).map(([value, name]) => (
                <option key={value} value={value}>
                  {name}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Що змінено">
          {(props) => (
            <select
              {...props}
              value={entityType}
              onChange={(event) => update({ entity: event.target.value, entityId: '' })}
            >
              <option value="">Усе</option>
              {Object.entries(entityTypeNames).map(([value, name]) => (
                <option key={value} value={value}>
                  {name}
                </option>
              ))}
            </select>
          )}
        </Field>
        {user.hotelId ? null : (
          <Field label="Готель">
            {(props) => <HotelSelect {...props} value={hotelId} onChange={(hotel) => update({ hotel })} allLabel="Уся мережа" />}
          </Field>
        )}
      </div>
      {userId || entityId ? (
        <div className="chips" aria-label="Звужено до">
          {userId ? (
            <button type="button" className="chip" aria-pressed="true" onClick={() => update({ user: '', userName: '' })}>
              Лише {userName || 'цей користувач'} ×
            </button>
          ) : null}
          {entityId ? (
            <button type="button" className="chip" aria-pressed="true" onClick={() => update({ entityId: '' })}>
              Лише {(entityTypeNames[entityType] ?? entityType).toLowerCase()} {entityId.slice(0, 8)}… ×
            </button>
          ) : null}
        </div>
      ) : null}
      {entries.isPending ? <Loading /> : null}
      <ErrorAlert error={fromError || toError ? null : entries.error} />
      {entries.data && entries.data.items.length === 0 ? <Empty>Записів за цей період немає.</Empty> : null}
      {entries.data && entries.data.items.length > 0 ? (
        <>
          <div className="table-wrap">
            <table className="audit-table">
              <thead>
                <tr>
                  <th>Коли</th>
                  <th>Хто</th>
                  <th>Дія</th>
                  <th>Що</th>
                  <th>Зміни</th>
                </tr>
              </thead>
              <tbody>
                {entries.data.items.map((entry: AuditEntry) => (
                  <tr key={entry.id}>
                    <td className="nowrap">
                      {formatDateTime(entry.occurredAtUtc)}
                      {user.hotelId ? null : <div className="muted small">{hotelName(entry.hotelId)}</div>}
                    </td>
                    <td>
                      {entry.userId ? (
                        <button
                          type="button"
                          className="link-button"
                          onClick={() => update({ user: entry.userId ?? '', userName: entry.userName ?? '' })}
                        >
                          {entry.userName ?? 'гість'}
                        </button>
                      ) : (
                        <span className="muted">{entry.action === 'LoginFailed' ? 'невідомий' : 'система'}</span>
                      )}
                    </td>
                    <td>
                      <Badge tone={actionTones[entry.action]}>{auditActionNames[entry.action]}</Badge>
                    </td>
                    <td>
                      {entry.entityId ? (
                        <button
                          type="button"
                          className="link-button"
                          title="Уся історія цього запису"
                          onClick={() => update({ entity: entry.entityType, entityId: entry.entityId ?? '' })}
                        >
                          {entityTypeNames[entry.entityType] ?? entry.entityType} {entry.entityId.slice(0, 8)}…
                        </button>
                      ) : (
                        (entityTypeNames[entry.entityType] ?? entry.entityType)
                      )}
                    </td>
                    <td>
                      <Changes changes={entry.changes} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager
            page={entries.data.page}
            totalPages={entries.data.totalPages}
            totalCount={entries.data.totalCount}
            onPage={(next) => update({ page: String(next) })}
          />
        </>
      ) : null}
    </section>
  )
}
