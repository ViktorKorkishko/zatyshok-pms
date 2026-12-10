import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import { useHotelRooms } from '../../api/lookups'
import type { MaintenanceIssue } from '../../api/types'
import { addDays, formatDate, nightsWord, roomStatusNames } from '../../format'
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
 * removed. Only a free room or one that needs cleaning can go out of order; the API says why another cannot. When the
 * category is now short of rooms for bookings already made, the dialog stays open with those nights (UC-16 A2).
 */
export function ReportIssueDialog({ room, taskId, onReported, onClose }: ReportIssueDialogProps) {
  const refresh = useRefresh()
  const toast = useToast()
  const rooms = useHotelRooms(undefined, { enabled: !room })
  const [roomId, setRoomId] = useState(room?.id ?? '')
  const [shortOf, setShortOf] = useState<MaintenanceIssue | null>(null)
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
      if (issue.shortage.length > 0) {
        setShortOf(issue)
      } else {
        onClose()
      }
    },
  })

  if (shortOf) {
    return <ShortageWarning issue={shortOf} onClose={onClose} />
  }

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

/** The warning of UC-16 A2: the nights on which the category now has more bookings than rooms to sell. */
function ShortageWarning({ issue, onClose }: { issue: MaintenanceIssue; onClose: () => void }) {
  const count = issue.shortage.length
  return (
    <Dialog title={`Номер ${issue.roomNumber} виведено на ремонт`} onClose={onClose}>
      <div className="form-stack">
        <Notice tone="warning">
          Номерів цієї категорії тепер менше, ніж підтверджених бронювань: на {count} {nightsWord(count)} з найближчих 30 комусь із
          гостей може не вистачити номера. Менеджерам готелю надіслано лист.
        </Notice>
        <div className="table-wrap">
          <table>
            <caption className="visually-hidden">Ночі, на які не вистачає номерів</caption>
            <thead>
              <tr>
                <th scope="col">Ніч</th>
                <th scope="col">Бронювань</th>
                <th scope="col">Номерів</th>
              </tr>
            </thead>
            <tbody>
              {issue.shortage.map((night) => (
                <tr key={night.night}>
                  <td>
                    {formatDate(night.night)} – {formatDate(addDays(night.night, 1))}
                  </td>
                  <td>{night.bookings}</td>
                  <td>{night.rooms}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="muted">Знайдіть цим гостям номер іншої категорії (апгрейд під час заселення) або домовтеся про швидший ремонт.</p>
        <div className="form-actions">
          <button type="button" className="btn btn-primary" onClick={onClose}>
            Зрозуміло
          </button>
        </div>
      </div>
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
