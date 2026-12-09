import { useMutation, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, unwrap } from '../../api/client'
import { useRefresh } from '../../api/invalidate'
import type { HousekeepingTask } from '../../api/types'
import { formatDateTime, formatTime, taskTypeNames, toIsoDate, todayIso } from '../../format'
import { Badge, Empty, ErrorAlert, Loading, PageHeader } from '../../ui/controls'
import { useToast } from '../../ui/toasts'
import { ReportIssueDialog } from '../maintenance/IssueDialogs'

function isToday(utc: string | null): boolean {
  return utc !== null && toIsoDate(new Date(utc)) === todayIso()
}

function due(task: HousekeepingTask): string | null {
  if (!task.dueAtUtc) {
    return null
  }

  return isToday(task.dueAtUtc) ? `до ${formatTime(task.dueAtUtc)}` : `до ${formatDateTime(task.dueAtUtc)}`
}

/**
 * The tasks of the housekeeper on her phone (UC-14, FR-28): the open ones first by priority and term, as the API
 * sorts them. A task takes two taps: «Почати», then «Готово»; a fault found in the room is reported from the task
 * before it is finished (UC-14 A1). The list refreshes every minute, so a new assignment shows up by itself.
 */
export function MyTasksPage() {
  const refresh = useRefresh()
  const toast = useToast()
  const [reportingFor, setReportingFor] = useState<HousekeepingTask | null>(null)
  // Tasks with a fault reported during the cleaning: the room stays out of order after «Готово» (UC-14 A1).
  const [withFault, setWithFault] = useState<string[]>([])

  const tasks = useQuery({
    queryKey: ['tasks', 'mine'],
    queryFn: () => unwrap(api.GET('/api/v1/housekeeping-tasks', { params: { query: { pageSize: 100 } } })),
    refetchInterval: 60_000,
  })
  const act = useMutation({
    mutationFn: ({ task, action }: { task: HousekeepingTask; action: 'start' | 'complete' }) =>
      unwrap(
        action === 'start'
          ? api.POST('/api/v1/housekeeping-tasks/{id}/start', { params: { path: { id: task.id } } })
          : api.POST('/api/v1/housekeeping-tasks/{id}/complete', { params: { path: { id: task.id } } }),
      ),
    onSuccess: async (task, { action }) => {
      await refresh('tasks', 'rooms', 'front-desk')
      toast(
        action === 'start'
          ? `Номер ${task.roomNumber}: прибирання розпочато.`
          : withFault.includes(task.id)
            ? `Номер ${task.roomNumber} прибрано; він лишається на ремонті.`
            : `Номер ${task.roomNumber} прибрано.`,
      )
    },
  })

  if (tasks.isPending) {
    return <Loading />
  }

  if (tasks.isError) {
    return <ErrorAlert error={tasks.error} />
  }

  const open = tasks.data.items.filter((task) => task.status === 'Assigned' || task.status === 'InProgress')
  const done = tasks.data.items.filter((task) => task.status === 'Done' && isToday(task.completedAtUtc))
  return (
    <section>
      <PageHeader title={`Мої завдання · ${open.length}`} />
      <ErrorAlert error={act.error} />
      {open.length === 0 ? <Empty>Завдань немає. Нові з’являться тут самі.</Empty> : null}
      <ul className="task-list" aria-label="Завдання">
        {open.map((task) => {
          const busy = act.isPending && act.variables?.task.id === task.id
          return (
            <li key={task.id} className="task-card">
              <div className="task-card-head">
                <span className="task-room">{task.roomNumber}</span>
                <span>{taskTypeNames[task.type]} прибирання</span>
                {task.priority === 1 ? <Badge tone="danger">Терміново</Badge> : null}
                {task.status === 'InProgress' ? <Badge tone="info">Виконується з {formatTime(task.startedAtUtc)}</Badge> : null}
                {due(task) ? <span className="muted">{due(task)}</span> : null}
              </div>
              {task.notes ? <p className="pre-line">{task.notes}</p> : null}
              <div className="task-buttons">
                {task.status === 'Assigned' ? (
                  <button
                    type="button"
                    className="btn btn-primary btn-large"
                    disabled={busy}
                    onClick={() => act.mutate({ task, action: 'start' })}
                  >
                    Почати
                  </button>
                ) : (
                  <>
                    <button type="button" className="btn btn-large" disabled={busy} onClick={() => setReportingFor(task)}>
                      Несправність
                    </button>
                    <button
                      type="button"
                      className="btn btn-primary btn-large"
                      disabled={busy}
                      onClick={() => act.mutate({ task, action: 'complete' })}
                    >
                      Готово
                    </button>
                  </>
                )}
              </div>
            </li>
          )
        })}
      </ul>
      {done.length > 0 ? (
        <div className="section">
          <h2>Виконано сьогодні · {done.length}</h2>
          <p className="muted">
            {done.map((task) => `${task.roomNumber} (${formatTime(task.completedAtUtc)})`).join(', ')}
          </p>
        </div>
      ) : null}
      {reportingFor ? (
        <ReportIssueDialog
          room={{ id: reportingFor.roomId, number: reportingFor.roomNumber }}
          taskId={reportingFor.id}
          onReported={() => setWithFault((ids) => [...ids, reportingFor.id])}
          onClose={() => setReportingFor(null)}
        />
      ) : null}
    </section>
  )
}
