import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import { useHotelRooms } from '../../api/lookups'
import type { MaintenanceIssue } from '../../api/types'
import { roomStatusNames } from '../../format'
import { ErrorAlert, Field, Notice } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'

interface ReportIssueDialogProps {
  /** The room the fault is in; without it the employee picks a free room or one that needs cleaning. */
  room?: { id: string; number: string }
  /** The cleaning task during which the housekeeper found the fault (UC-14 A1). */
  taskId?: string
  onReported?: () => void
  onClose: () => void
}

/**
 * A fault of a room (FR-30, UC-16): the room goes out of order and out of the availability until the fault is
 * removed. Only a free room or one that needs cleaning can go out of order; the API says why another cannot.
 */
export function ReportIssueDialog({ room, taskId, onReported, onClose }: ReportIssueDialogProps) {
  const refresh = useRefresh()
  const toast = useToast()
  const rooms = useHotelRooms(undefined, { enabled: !room })
  const [roomId, setRoomId] = useState(room?.id ?? '')
  const candidates = (rooms.data ?? []).filter((r) => r.status === 'Free' || r.status === 'Dirty')
  const report = useMutation({
    mutationFn: (description: string) =>
      unwrap(
        api.POST('/api/v1/maintenance-issues', {
          body: { roomId, description, housekeepingTaskId: taskId ?? null },
        }),
      ),
    onSuccess: async (issue) => {
      await refresh('rooms', 'issues', 'tasks', 'front-desk')
      toast(`Номер ${issue.roomNumber} виведено на ремонт.`)
      onReported?.()
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    report.mutate(String(new FormData(event.currentTarget).get('description') ?? '').trim())
  }

  const roomError = fieldError(report.error, 'roomId')
  const descriptionError = fieldError(report.error, 'description')
  return (
    <Dialog title={room ? `Несправність у номері ${room.number}` : 'Несправність номера'} onClose={onClose}>
      <form className="form-stack" onSubmit={submit}>
        <ErrorAlert error={roomError || descriptionError ? null : report.error} />
        {room ? null : (
          <Field label="Номер" error={roomError} hint="Вільні номери і ті, що потребують прибирання">
            {(props) => (
              <select {...props} value={roomId} onChange={(event) => setRoomId(event.target.value)} required>
                <option value="">Оберіть номер</option>
                {candidates.map((r) => (
                  <option key={r.id} value={r.id}>
                    {r.number} · {r.roomCategoryName} · {roomStatusNames[r.status].toLowerCase()}
                  </option>
                ))}
              </select>
            )}
          </Field>
        )}
        <Field label="Що несправно" error={descriptionError}>
          {(props) => (
            <textarea {...props} name="description" maxLength={2000} rows={4} required placeholder="Не охолоджує кондиціонер." />
          )}
        </Field>
        <Notice>Номер не продаватиметься, доки несправність не усунуть.</Notice>
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-danger-fill" disabled={report.isPending}>
            Вивести на ремонт
          </button>
        </div>
      </form>
    </Dialog>
  )
}

/**
 * Return of a room to service after the repair (FR-30): the fault closes, the room needs cleaning and the system
 * plans a deep cleaning for it (FR-27).
 */
export function ResolveIssueDialog({ issue, onClose }: { issue: MaintenanceIssue; onClose: () => void }) {
  const refresh = useRefresh()
  const toast = useToast()
  const resolve = useMutation({
    mutationFn: (resolutionNote: string | null) =>
      unwrap(
        api.POST('/api/v1/maintenance-issues/{id}/resolve', {
          params: { path: { id: issue.id } },
          body: { resolutionNote },
        }),
      ),
    onSuccess: async () => {
      await refresh('rooms', 'issues', 'tasks', 'front-desk')
      toast(`Номер ${issue.roomNumber} повернуто в експлуатацію; для нього створено генеральне прибирання.`)
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const note = String(new FormData(event.currentTarget).get('resolutionNote') ?? '').trim()
    resolve.mutate(note || null)
  }

  const noteError = fieldError(resolve.error, 'resolutionNote')
  return (
    <Dialog title={`Повернути номер ${issue.roomNumber} в експлуатацію`} onClose={onClose}>
      <form className="form-stack" onSubmit={submit}>
        <ErrorAlert error={noteError ? null : resolve.error} />
        <p>
          <span className="muted">Несправність:</span> {issue.description}
        </p>
        <Field label="Що зроблено" error={noteError}>
          {(props) => <textarea {...props} name="resolutionNote" maxLength={2000} rows={3} placeholder="Замінено компресор." />}
        </Field>
        <Notice>Після повернення номер потребуватиме прибирання; завдання для покоївок система створить сама.</Notice>
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-primary" disabled={resolve.isPending}>
            Повернути в експлуатацію
          </button>
        </div>
      </form>
    </Dialog>
  )
}
