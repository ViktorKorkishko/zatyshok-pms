import { useMutation, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import type { MaintenanceIssue, Room } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { formatDateTime } from '../../format'
import { ErrorAlert, Field, Notice } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'
import { ReportIssueDialog, ResolveIssueDialog } from '../maintenance/IssueDialogs'
import { RoomFormDialog } from './RoomFormDialog'
import { RoomStatusBadge } from './RoomStatusBadge'

/**
 * The card of a room: its state, notes and faults (FR-30). A note is added by anyone who works with the room; a
 * fault takes a free room or one that needs cleaning out of service; the manager takes a room out of the list.
 */
export function RoomDialog({ room: listed, onClose }: { room: Room; onClose: () => void }) {
  const user = useUser()
  const refresh = useRefresh()
  const toast = useToast()
  const [reporting, setReporting] = useState(false)
  const [resolving, setResolving] = useState<MaintenanceIssue | null>(null)
  const [confirmingSwitch, setConfirmingSwitch] = useState(false)
  const [editing, setEditing] = useState(false)
  const [confirmingDelete, setConfirmingDelete] = useState(false)
  const [note, setNote] = useState('')

  const room = useQuery({
    queryKey: ['rooms', listed.id],
    queryFn: () => unwrap(api.GET('/api/v1/rooms/{id}', { params: { path: { id: listed.id } } })),
    initialData: listed,
    staleTime: 0,
  }).data
  const issues = useQuery({
    queryKey: ['issues', 'room', room.id],
    queryFn: () =>
      unwrap(api.GET('/api/v1/maintenance-issues', { params: { query: { roomId: room.id, isOpen: true, pageSize: 10 } } })),
    enabled: room.status === 'OutOfOrder' && allows(user.role, 'viewIssues'),
  })

  const addNote = useMutation({
    mutationFn: (text: string) =>
      unwrap(api.POST('/api/v1/rooms/{id}/notes', { params: { path: { id: room.id } }, body: { note: text } })),
    onSuccess: async () => {
      await refresh('rooms')
      setNote('')
      toast(`Примітку до номера ${room.number} додано.`)
    },
  })
  const switchService = useMutation({
    mutationFn: () =>
      unwrap(
        room.isActive
          ? api.POST('/api/v1/rooms/{id}/deactivate', { params: { path: { id: room.id } } })
          : api.POST('/api/v1/rooms/{id}/activate', { params: { path: { id: room.id } } }),
      ),
    onSuccess: async (result) => {
      await refresh('rooms', 'front-desk')
      toast(result.isActive ? `Номер ${result.number} знову діє.` : `Номер ${result.number} деактивовано.`)
      onClose()
    },
  })

  // A room without bookings, tasks and faults is deleted; one with history is only deactivated (UC-08), as the API
  // answers.
  const remove = useMutation({
    mutationFn: () => unwrap(api.DELETE('/api/v1/rooms/{id}', { params: { path: { id: room.id } } })),
    onSuccess: async () => {
      await refresh('rooms', 'front-desk')
      toast(`Номер ${room.number} видалено.`)
      onClose()
    },
    onError: () => setConfirmingDelete(false),
  })

  function submitNote(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (note.trim()) {
      addNote.mutate(note.trim())
    }
  }

  const canReport = allows(user.role, 'reportIssues') && room.isActive
  return (
    <Dialog title={`Номер ${room.number}`} onClose={onClose}>
      <div className="form-stack">
        <dl className="details">
          <dt>Стан</dt>
          <dd>
            <RoomStatusBadge room={room} />
          </dd>
          <dt>Категорія</dt>
          <dd>
            {room.roomCategoryName}, до {room.capacity} гостей
          </dd>
          <dt>Поверх</dt>
          <dd>{room.floor}</dd>
          {room.amenities ? (
            <>
              <dt>Зручності</dt>
              <dd>{room.amenities}</dd>
            </>
          ) : null}
          <dt>Примітки</dt>
          <dd className="pre-line">{room.notes ?? '—'}</dd>
        </dl>

        {issues.data?.items.map((issue) => (
          <div key={issue.id} className="card">
            <strong>Несправність:</strong> {issue.description}
            <div className="muted small">
              {issue.reportedByName}, {formatDateTime(issue.reportedAtUtc)}
            </div>
            {allows(user.role, 'resolveIssues') ? (
              <button type="button" className="btn btn-small" onClick={() => setResolving(issue)}>
                Повернути в експлуатацію
              </button>
            ) : null}
          </div>
        ))}

        {allows(user.role, 'addRoomNote') ? (
          <form className="form-stack" onSubmit={submitNote}>
            <ErrorAlert error={fieldError(addNote.error, 'note') ? null : addNote.error} />
            <Field label="Нова примітка" error={fieldError(addNote.error, 'note')}>
              {(props) => (
                <textarea
                  {...props}
                  rows={2}
                  maxLength={1000}
                  value={note}
                  onChange={(event) => setNote(event.target.value)}
                  placeholder="Скриплять двері шафи."
                />
              )}
            </Field>
            <div className="form-actions">
              <button type="submit" className="btn" disabled={addNote.isPending || !note.trim()}>
                Додати примітку
              </button>
            </div>
          </form>
        ) : null}

        {canReport && (room.status === 'Free' || room.status === 'Dirty') ? (
          <button type="button" className="btn btn-danger" onClick={() => setReporting(true)}>
            Повідомити про несправність
          </button>
        ) : null}
        {canReport && room.status === 'Occupied' ? (
          <Notice>
            У номері живе гість: запишіть несправність у примітку, а після його виїзду виведіть номер на ремонт.
          </Notice>
        ) : null}
        {canReport && room.status === 'Reserved' ? (
          <Notice>Номер призначено гостю: щоб вивести його на ремонт, рецепція спершу знімає призначення.</Notice>
        ) : null}

        {allows(user.role, 'manageRooms') ? (
          <div className="card">
            <ErrorAlert error={remove.error} />
            {confirmingDelete ? (
              <>
                <p>Номер {room.number} буде видалено назавжди. Видалити?</p>
                <div className="form-actions">
                  <button type="button" className="btn" onClick={() => setConfirmingDelete(false)}>
                    Ні
                  </button>
                  <button type="button" className="btn btn-danger-fill" disabled={remove.isPending} onClick={() => remove.mutate()}>
                    Так, видалити
                  </button>
                </div>
              </>
            ) : (
              <div className="form-actions">
                <button type="button" className="btn" onClick={() => setEditing(true)}>
                  Змінити характеристики
                </button>
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    remove.reset()
                    setConfirmingDelete(true)
                  }}
                >
                  Видалити номер
                </button>
              </div>
            )}
          </div>
        ) : null}

        {allows(user.role, 'switchRoomService') ? (
          <div className="card">
            <ErrorAlert error={switchService.error} />
            {confirmingSwitch ? (
              <>
                <p>
                  {room.isActive
                    ? 'Деактивований номер зникне з доступності й зі списків. Деактивувати?'
                    : 'Номер знову з’явиться в доступності. Активувати?'}
                </p>
                <div className="form-actions">
                  <button type="button" className="btn" onClick={() => setConfirmingSwitch(false)}>
                    Ні
                  </button>
                  <button
                    type="button"
                    className={room.isActive ? 'btn btn-danger-fill' : 'btn btn-primary'}
                    disabled={switchService.isPending}
                    onClick={() => switchService.mutate()}
                  >
                    {room.isActive ? 'Так, деактивувати' : 'Так, активувати'}
                  </button>
                </div>
              </>
            ) : (
              <button type="button" className="btn" onClick={() => setConfirmingSwitch(true)}>
                {room.isActive ? 'Деактивувати номер' : 'Активувати номер'}
              </button>
            )}
          </div>
        ) : null}
      </div>
      {reporting ? <ReportIssueDialog room={room} onClose={() => setReporting(false)} /> : null}
      {resolving ? <ResolveIssueDialog issue={resolving} onClose={() => setResolving(null)} /> : null}
      {editing ? <RoomFormDialog room={room} onClose={() => setEditing(false)} /> : null}
    </Dialog>
  )
}
