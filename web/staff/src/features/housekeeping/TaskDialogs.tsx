import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import { useHotelRooms, useHousekeepers } from '../../api/lookups'
import type { HousekeepingTask, HousekeepingTaskType } from '../../api/types'
import { priorityNames, roomStatusNames, taskTitleNames, taskTypeNames } from '../../format'
import { ErrorAlert, Field, Loading } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'

/**
 * An unplanned or deep cleaning (UC-15, FR-27); the cleanings after departure are planned by the system. Once the
 * task exists, the dialog to assign it opens, since the head housekeeper does both at once.
 */
export function NewTaskDialog({ onCreated, onClose }: { onCreated: (task: HousekeepingTask) => void; onClose: () => void }) {
  const refresh = useRefresh()
  const toast = useToast()
  const rooms = useHotelRooms(undefined)
  const create = useMutation({
    mutationFn: (body: {
      roomId: string
      type: HousekeepingTaskType
      priority: number
      dueAtUtc: string | null
      notes: string | null
    }) => unwrap(api.POST('/api/v1/housekeeping-tasks', { body })),
    onSuccess: async (task) => {
      await refresh('tasks')
      toast(`Завдання для номера ${task.roomNumber} створено.`)
      onCreated(task)
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const dueAt = String(form.get('dueAt') ?? '')
    const notes = String(form.get('notes') ?? '').trim()
    create.mutate({
      roomId: String(form.get('roomId')),
      type: form.get('type') as HousekeepingTaskType,
      priority: Number(form.get('priority')),
      // datetime-local is the time of the computer; the API keeps UTC.
      dueAtUtc: dueAt ? new Date(dueAt).toISOString() : null,
      notes: notes || null,
    })
  }

  const error = (name: string) => fieldError(create.error, name)
  const hasFieldError = ['roomId', 'type', 'priority', 'dueAtUtc', 'notes'].some((name) => error(name))
  return (
    <Dialog title="Нове завдання на прибирання" onClose={onClose}>
      <form className="form-grid" onSubmit={submit}>
        <div className="field-wide">
          <ErrorAlert error={hasFieldError ? null : create.error} />
        </div>
        <Field label="Номер" error={error('roomId')}>
          {(props) => (
            <select {...props} name="roomId" required defaultValue="">
              <option value="">Оберіть номер</option>
              {rooms.data?.map((room) => (
                <option key={room.id} value={room.id}>
                  {room.number} · {roomStatusNames[room.status].toLowerCase()}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Тип" error={error('type')}>
          {(props) => (
            <select {...props} name="type" defaultValue="Routine">
              <option value="Routine">{taskTypeNames.Routine}</option>
              <option value="Deep">{taskTypeNames.Deep}</option>
            </select>
          )}
        </Field>
        <Field label="Пріоритет" error={error('priority')}>
          {(props) => (
            <select {...props} name="priority" defaultValue="2">
              {[1, 2, 3].map((value) => (
                <option key={value} value={value}>
                  {priorityNames[value]}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Виконати до" error={error('dueAtUtc')}>
          {(props) => <input {...props} name="dueAt" type="datetime-local" />}
        </Field>
        <Field label="Примітки" error={error('notes')} wide>
          {(props) => <textarea {...props} name="notes" maxLength={1000} rows={2} placeholder="Гість просить до 12:00." />}
        </Field>
        <div className="form-actions field-wide">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-primary" disabled={create.isPending}>
            Створити і призначити
          </button>
        </div>
      </form>
    </Dialog>
  )
}

/** Assignment or reassignment of a task to a housekeeper of the hotel (UC-15, A1), also when the work started. */
export function AssignTaskDialog({ task, onClose }: { task: HousekeepingTask; onClose: () => void }) {
  const refresh = useRefresh()
  const toast = useToast()
  const housekeepers = useHousekeepers(undefined)
  const [picked, setPicked] = useState(task.assignedToUserId ?? '')
  // The only housekeeper of the hotel is offered at once.
  const userId = picked || (housekeepers.data?.length === 1 ? housekeepers.data[0].id : '')
  const assign = useMutation({
    mutationFn: () =>
      unwrap(
        api.POST('/api/v1/housekeeping-tasks/{id}/assign', {
          params: { path: { id: task.id } },
          body: { assignedToUserId: userId },
        }),
      ),
    onSuccess: async (result) => {
      await refresh('tasks')
      toast(`Номер ${result.roomNumber}: завдання отримала ${result.assigneeName ?? 'покоївка'}.`)
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    assign.mutate()
  }

  return (
    <Dialog title={`Номер ${task.roomNumber}: хто прибиратиме`} onClose={onClose}>
      <form className="form-stack" onSubmit={submit}>
        <ErrorAlert error={assign.error} />
        {housekeepers.isPending ? <Loading /> : null}
        <ErrorAlert error={housekeepers.error} />
        {housekeepers.data?.length === 0 ? <p>У готелі немає покоївок з діючим обліковим записом.</p> : null}
        <fieldset className="plain">
          <legend className="field-label">Покоївка</legend>
          <ul className="option-list">
            {housekeepers.data?.map((housekeeper) => (
              <li key={housekeeper.id}>
                <label>
                  <input
                    type="radio"
                    name="housekeeper"
                    value={housekeeper.id}
                    checked={userId === housekeeper.id}
                    onChange={() => setPicked(housekeeper.id)}
                  />
                  {housekeeper.fullName}
                  {housekeeper.id === task.assignedToUserId ? <span className="muted small">зараз</span> : null}
                </label>
              </li>
            ))}
          </ul>
        </fieldset>
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose}>
            Пізніше
          </button>
          <button
            type="submit"
            className="btn btn-primary"
            disabled={assign.isPending || !userId || userId === task.assignedToUserId}
          >
            Призначити
          </button>
        </div>
      </form>
    </Dialog>
  )
}

/** Cancellation of a task that is no longer needed (UC-14 A2), for example the guest asked not to clean. */
export function CancelTaskDialog({ task, onClose }: { task: HousekeepingTask; onClose: () => void }) {
  const refresh = useRefresh()
  const toast = useToast()
  const cancel = useMutation({
    mutationFn: () =>
      unwrap(api.POST('/api/v1/housekeeping-tasks/{id}/cancel', { params: { path: { id: task.id } } })),
    onSuccess: async (result) => {
      await refresh('tasks')
      toast(`Завдання для номера ${result.roomNumber} скасовано.`)
      onClose()
    },
  })

  return (
    <Dialog title={`Скасувати прибирання номера ${task.roomNumber}?`} onClose={onClose}>
      <div className="form-stack">
        <ErrorAlert error={cancel.error} />
        <p>
          {taskTitleNames[task.type]}
          {task.assigneeName ? `, виконавиця ${task.assigneeName}` : ''}. Стан номера не зміниться.
        </p>
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose} data-autofocus>
            Ні
          </button>
          <button type="button" className="btn btn-danger-fill" disabled={cancel.isPending} onClick={() => cancel.mutate()}>
            Скасувати завдання
          </button>
        </div>
      </div>
    </Dialog>
  )
}
