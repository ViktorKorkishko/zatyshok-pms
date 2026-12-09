import { useMutation, useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { useRefresh } from '../../api/invalidate'
import type { RoomOption, Stay } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { formatDate } from '../../format'
import { ErrorAlert, Field, Loading, Notice } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'
import { GuestDocumentForm } from '../guests/GuestDocumentForm'

/** A room can take the guest when it is free, or reserved for this very booking; a dirty one waits for cleaning. */
function canTake(room: RoomOption): boolean {
  return room.status === 'Free' || (room.status === 'Reserved' && room.isReservedForThisBooking)
}

/** The room to offer first: the one reserved for the booking, otherwise a free room of the booked category. */
function suggestedRoom(rooms: RoomOption[]): RoomOption | undefined {
  return rooms.find((room) => room.isReservedForThisBooking) ?? rooms.find((room) => room.isBookedCategory && canTake(room))
}

function roomNote(room: RoomOption): string {
  if (room.isReservedForThisBooking) {
    return 'закріплений за бронюванням'
  }

  if (room.status === 'Dirty') {
    return 'чекає прибирання'
  }

  return room.isBookedCategory ? 'вільний' : 'вільний, інша категорія'
}

/**
 * Check-in (FR-19, UC-12): the suggested room is already chosen, so the operator confirms with Enter. A room of
 * another category is an upgrade at the price of the booked one (UC-12 A1); a guest without a document gets the
 * document form first (UC-12 A3).
 */
export function CheckInDialog({ stay, onClose }: { stay: Stay; onClose: () => void }) {
  const user = useUser()
  const refresh = useRefresh()
  const toast = useToast()
  const [hurried, setHurried] = useState<string[]>([])
  const [chosen, setChosen] = useState<string>()
  const [documentSaved, setDocumentSaved] = useState(false)

  const rooms = useQuery({
    queryKey: ['front-desk', 'rooms', stay.bookingId],
    queryFn: () =>
      unwrap(api.GET('/api/v1/front-desk/bookings/{id}/rooms', { params: { path: { id: stay.bookingId } } })),
  })

  const checkIn = useMutation({
    mutationFn: (body: { roomId: string; comment?: string }) =>
      unwrap(
        api.POST('/api/v1/front-desk/bookings/{id}/check-in', { params: { path: { id: stay.bookingId } }, body }),
      ),
    onSuccess: async (result) => {
      await refresh('front-desk', 'bookings', 'rooms', 'invoices')
      toast(`${result.guestName}: заселено в номер ${result.roomNumber}.`)
      onClose()
    },
  })

  // UC-12 A1: the guest waits, so the cleaning of a dirty room of the booked category goes first for the housekeeper.
  const hurry = useMutation({
    mutationFn: (room: RoomOption) =>
      unwrap(api.POST('/api/v1/housekeeping-tasks/urgent', { body: { roomId: room.id } })).then(() => room),
    onSuccess: async (room) => {
      setHurried((ids) => [...ids, room.id])
      await refresh('tasks')
      toast(`Прибирання номера ${room.number} стало терміновим: покоївка побачить його першим.`)
    },
  })

  const options = rooms.data ?? []
  const roomId = chosen ?? suggestedRoom(options)?.id
  const room = options.find((option) => option.id === roomId)
  const needsDocument = !stay.guestHasDocument && !documentSaved

  // Once the room is chosen, Enter checks the guest in (NFR-11).
  const submitRef = useRef<HTMLButtonElement>(null)
  const ready = Boolean(roomId) && !needsDocument
  useEffect(() => {
    if (ready) {
      submitRef.current?.focus()
    }
  }, [ready])

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!roomId) {
      return
    }

    const comment = String(new FormData(event.currentTarget).get('comment') ?? '').trim()
    checkIn.mutate({ roomId, comment: comment || undefined })
  }

  return (
    <Dialog title={`Заселення: ${stay.guestName}`} onClose={onClose} wide>
      <p className="muted">
        Бронювання № {stay.bookingNumber} · {stay.roomCategoryName} · {formatDate(stay.checkInDate)} –{' '}
        {formatDate(stay.checkOutDate)} · гостей: {stay.guestsCount}
      </p>
      {needsDocument ? <GuestDocumentForm guestId={stay.guestId} onSaved={() => setDocumentSaved(true)} /> : null}
      <form className="form-stack section" onSubmit={submit}>
        <ErrorAlert error={checkIn.error} />
        {rooms.isPending ? <Loading label="Підбираємо номери…" /> : null}
        <ErrorAlert error={rooms.error} />
        <ErrorAlert error={hurry.error} />
        {rooms.data && options.length === 0 ? (
          <Notice tone="warning">Немає вільних номерів, що вміщують гостей. Перевірте стан номерів.</Notice>
        ) : null}
        {options.length > 0 ? (
          <fieldset className="plain">
            <legend className="field-label">Номер</legend>
            <ul className="option-list">
              {options.map((option) => (
                <li key={option.id}>
                  <label>
                    <input
                      type="radio"
                      name="roomId"
                      value={option.id}
                      checked={option.id === roomId}
                      disabled={!canTake(option)}
                      onChange={() => setChosen(option.id)}
                    />
                    <strong>{option.number}</strong>
                    <span>
                      {option.roomCategoryName}, поверх {option.floor}
                    </span>
                    <span className="muted small">{roomNote(option)}</span>
                  </label>
                  {option.status === 'Dirty' && allows(user.role, 'hurryCleaning') ? (
                    <button
                      type="button"
                      className="btn btn-small"
                      disabled={hurried.includes(option.id) || hurry.isPending}
                      onClick={() => hurry.mutate(option)}
                    >
                      {hurried.includes(option.id) ? 'Прибирання термінове' : 'Прибрати першочергово'}
                    </button>
                  ) : null}
                </li>
              ))}
            </ul>
          </fieldset>
        ) : null}
        {room && !room.isBookedCategory ? (
          <Notice>Номер іншої категорії: гість платить за тарифом заброньованої категорії, заміну буде записано в історію бронювання.</Notice>
        ) : null}
        <Field label="Коментар">{(props) => <input {...props} name="comment" maxLength={500} />}</Field>
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button
            type="submit"
            className="btn btn-primary"
            ref={submitRef}
            disabled={!ready || checkIn.isPending}
          >
            Заселити{room ? ` у ${room.number}` : ''}
          </button>
        </div>
      </form>
    </Dialog>
  )
}

