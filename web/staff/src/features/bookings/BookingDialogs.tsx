import { useMutation } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import { useRoomCategories } from '../../api/lookups'
import type { Booking } from '../../api/types'
import { ErrorAlert, Field } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'

/**
 * Change of a new or confirmed booking (FR-14): dates, category, guests and wishes. The API checks the
 * availability again and counts the price anew; the letter about the change goes to the guest.
 */
export function EditBookingDialog({ booking, onClose }: { booking: Booking; onClose: () => void }) {
  const refresh = useRefresh()
  const toast = useToast()
  const categories = useRoomCategories()
  const change = useMutation({
    mutationFn: (body: { checkIn: string; checkOut: string; roomCategoryId: string; guestsCount: number; wishes: string | null }) =>
      unwrap(api.PUT('/api/v1/bookings/{id}', { params: { path: { id: booking.id } }, body })),
    onSuccess: async (result) => {
      // New dates change the nights of a prepaid invoice too (FR-31).
      await refresh('bookings', 'front-desk', 'invoices')
      toast(`Бронювання № ${result.number} змінено.`)
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const wishes = String(form.get('wishes') ?? '').trim()
    change.mutate({
      checkIn: String(form.get('checkIn')),
      checkOut: String(form.get('checkOut')),
      roomCategoryId: String(form.get('roomCategoryId')),
      guestsCount: Number(form.get('guestsCount')),
      wishes: wishes || null,
    })
  }

  const error = (name: string) => fieldError(change.error, name)
  const hasFieldError = ['checkIn', 'checkOut', 'roomCategoryId', 'guestsCount', 'wishes'].some((name) => error(name))
  return (
    <Dialog title={`Зміна бронювання № ${booking.number}`} onClose={onClose}>
      <form className="form-grid" onSubmit={submit}>
        <div className="field-wide">
          <ErrorAlert error={hasFieldError ? null : change.error} />
        </div>
        <Field label="Заїзд" error={error('checkIn')}>
          {(props) => <input {...props} name="checkIn" type="date" defaultValue={booking.checkInDate} required />}
        </Field>
        <Field label="Виїзд" error={error('checkOut')}>
          {(props) => <input {...props} name="checkOut" type="date" defaultValue={booking.checkOutDate} required />}
        </Field>
        <Field label="Категорія" error={error('roomCategoryId')}>
          {(props) => (
            <select {...props} name="roomCategoryId" defaultValue={booking.roomCategoryId}>
              {categories.data?.map((category) => (
                <option key={category.id} value={category.id}>
                  {category.name} (до {category.capacity} гостей)
                </option>
              )) ?? <option value={booking.roomCategoryId}>{booking.roomCategoryName}</option>}
            </select>
          )}
        </Field>
        <Field label="Гостей" error={error('guestsCount')}>
          {(props) => <input {...props} name="guestsCount" type="number" min={1} max={10} defaultValue={booking.guestsCount} />}
        </Field>
        <Field label="Побажання" error={error('wishes')} wide>
          {(props) => <textarea {...props} name="wishes" maxLength={1000} defaultValue={booking.wishes ?? ''} />}
        </Field>
        <div className="form-actions field-wide">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-primary" disabled={change.isPending}>
            Зберегти зміни
          </button>
        </div>
      </form>
    </Dialog>
  )
}

/** Cancellation by the operator with the reason (FR-15); the guest gets a letter. */
export function CancelBookingDialog({ booking, onClose }: { booking: Booking; onClose: () => void }) {
  const refresh = useRefresh()
  const toast = useToast()
  const cancel = useMutation({
    mutationFn: (reason: string) =>
      unwrap(api.POST('/api/v1/bookings/{id}/cancel', { params: { path: { id: booking.id } }, body: { reason } })),
    onSuccess: async (result) => {
      await refresh('bookings', 'front-desk')
      toast(`Бронювання № ${result.number} скасовано.`)
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    cancel.mutate(String(new FormData(event.currentTarget).get('reason') ?? '').trim())
  }

  return (
    <Dialog title={`Скасування бронювання № ${booking.number}`} onClose={onClose}>
      <form className="form-stack" onSubmit={submit}>
        <ErrorAlert error={fieldError(cancel.error, 'reason') ? null : cancel.error} />
        <Field label="Причина" error={fieldError(cancel.error, 'reason')}>
          {(props) => <textarea {...props} name="reason" maxLength={500} required />}
        </Field>
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose}>
            Не скасовувати
          </button>
          <button type="submit" className="btn btn-primary btn-danger-fill" disabled={cancel.isPending}>
            Скасувати бронювання
          </button>
        </div>
      </form>
    </Dialog>
  )
}
