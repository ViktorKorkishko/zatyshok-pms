import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { api, unwrap } from '../../api/client'
import { useHousekeepers } from '../../api/lookups'
import type { HousekeepingTask, HousekeepingTaskStatus } from '../../api/types'
import { formatDateTime, priorityNames, taskStatusNames, taskTypeNames } from '../../format'
import { Badge, Empty, ErrorAlert, Field, Loading, PageHeader, Pager, type Tone } from '../../ui/controls'
import { AssignTaskDialog, CancelTaskDialog, NewTaskDialog } from './TaskDialogs'

const statusTones: Record<HousekeepingTaskStatus, Tone> = {
  New: 'warning',
  Assigned: 'info',
  InProgress: 'info',
  Done: 'success',
  Cancelled: 'muted',
}

const openStatuses: HousekeepingTaskStatus[] = ['New', 'Assigned', 'InProgress']

/**
 * The cleaning of the hotel for the head housekeeper and the manager (UC-15, FR-27, FR-28): the new tasks (after a
 * departure or a repair) wait for a housekeeper; the open ones come first, by priority and term.
 */
export function HousekeepingPage() {
  const [params, setParams] = useSearchParams()
  const status = (params.get('status') ?? '') as HousekeepingTaskStatus | ''
  const assignee = params.get('assignee') ?? ''
  const page = Number(params.get('page') ?? 1)
  const [creating, setCreating] = useState(false)
  const [assigning, setAssigning] = useState<HousekeepingTask | null>(null)
  const [cancelling, setCancelling] = useState<HousekeepingTask | null>(null)
  const housekeepers = useHousekeepers(undefined)

  const tasks = useQuery({
    queryKey: ['tasks', 'list', { status, assignee, page }],
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/housekeeping-tasks', {
          params: {
            query: { status: status || undefined, assignedToUserId: assignee || undefined, page, pageSize: 25 },
          },
        }),
      ),
    placeholderData: keepPreviousData,
    refetchInterval: 60_000,
  })

  function update(changes: Record<string, string>) {
    const next = new URLSearchParams(params)
    Object.entries(changes).forEach(([key, value]) => (value ? next.set(key, value) : next.delete(key)))
    if (!('page' in changes)) {
      next.delete('page')
    }

    setParams(next, { replace: true })
  }

  return (
    <section>
      <PageHeader title="Прибирання">
        <button type="button" className="btn btn-primary" onClick={() => setCreating(true)}>
          Нове завдання
        </button>
      </PageHeader>
      <div className="filters">
        <Field label="Стан">
          {(props) => (
            <select {...props} value={status} onChange={(event) => update({ status: event.target.value })}>
              <option value="">Усі</option>
              {Object.entries(taskStatusNames).map(([value, name]) => (
                <option key={value} value={value}>
                  {name}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Покоївка">
          {(props) => (
            <select {...props} value={assignee} onChange={(event) => update({ assignee: event.target.value })}>
              <option value="">Усі</option>
              {housekeepers.data?.map((housekeeper) => (
                <option key={housekeeper.id} value={housekeeper.id}>
                  {housekeeper.fullName}
                </option>
              ))}
            </select>
          )}
        </Field>
      </div>
      {tasks.isPending ? <Loading /> : null}
      <ErrorAlert error={tasks.error} />
      {tasks.data && tasks.data.items.length === 0 ? <Empty>Завдань не знайдено.</Empty> : null}
      {tasks.data && tasks.data.items.length > 0 ? (
        <>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Номер</th>
                  <th>Прибирання</th>
                  <th>Пріоритет</th>
                  <th>Стан</th>
                  <th>Покоївка</th>
                  <th>Термін</th>
                  <th>Створено</th>
                  <th aria-label="Дії" />
                </tr>
              </thead>
              <tbody>
                {tasks.data.items.map((task) => {
                  const open = openStatuses.includes(task.status)
                  return (
                    <tr key={task.id}>
                      <td>
                        <strong>{task.roomNumber}</strong>
                      </td>
                      <td>
                        {taskTypeNames[task.type]}
                        {task.notes ? <div className="muted small">{task.notes}</div> : null}
                      </td>
                      <td className={task.priority === 1 ? 'text-danger' : undefined}>{priorityNames[task.priority]}</td>
                      <td>
                        <Badge tone={statusTones[task.status]}>{taskStatusNames[task.status]}</Badge>
                      </td>
                      <td>{task.assigneeName ?? '—'}</td>
                      <td className="nowrap">{formatDateTime(task.dueAtUtc)}</td>
                      <td className="nowrap">
                        {formatDateTime(task.createdAtUtc)}
                        {task.createdByUserId ? null : <div className="muted small">системою</div>}
                      </td>
                      <td>
                        {open ? (
                          <div className="actions-cell stacked">
                            <button
                              type="button"
                              className={task.status === 'New' ? 'btn btn-small btn-primary' : 'btn btn-small'}
                              onClick={() => setAssigning(task)}
                            >
                              {task.status === 'New' ? 'Призначити' : 'Перепризначити'}
                            </button>
                            <button type="button" className="btn btn-small btn-ghost" onClick={() => setCancelling(task)}>
                              Скасувати
                            </button>
                          </div>
                        ) : null}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
          <Pager
            page={tasks.data.page}
            totalPages={tasks.data.totalPages}
            totalCount={tasks.data.totalCount}
            onPage={(next) => update({ page: String(next) })}
          />
        </>
      ) : null}
      {creating ? (
        <NewTaskDialog
          onClose={() => setCreating(false)}
          onCreated={(task) => {
            setCreating(false)
            setAssigning(task)
          }}
        />
      ) : null}
      {assigning ? <AssignTaskDialog task={assigning} onClose={() => setAssigning(null)} /> : null}
      {cancelling ? <CancelTaskDialog task={cancelling} onClose={() => setCancelling(null)} /> : null}
    </section>
  )
}
