import { useMutation } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import { useRoomCategories } from '../../api/lookups'
import type { Room } from '../../api/types'
import { ErrorAlert, Field } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'

interface RoomFormDialogProps {
  /** The room to change; without it a new room of the hotel is added. */
  room?: Room
  /** The hotel of a new room. */
  hotelId?: string
  onClose: () => void
  onSaved?: (room: Room) => void
}

interface RoomFields {
  number: string
  floor: number | null
  roomCategoryId: string
  capacity: number | null
  amenities: string | null
  notes: string | null
}

/**
 * A room of the hotel (FR-06, UC-08): the manager adds one or changes its characteristics. The number is unique in
 * the hotel; the capacity of a new room is that of its category unless given.
 */
export function RoomFormDialog({ room, hotelId, onClose, onSaved }: RoomFormDialogProps) {
  const refresh = useRefresh()
  const toast = useToast()
  const categories = useRoomCategories()
  const save = useMutation({
    mutationFn: (body: RoomFields) =>
      room
        ? unwrap(api.PUT('/api/v1/rooms/{id}', { params: { path: { id: room.id } }, body }))
        : unwrap(api.POST('/api/v1/rooms', { body: { ...body, hotelId: hotelId ?? '' } })),
    onSuccess: async (result) => {
      await refresh('rooms', 'front-desk')
      toast(room ? `Номер ${result.number} збережено.` : `Номер ${result.number} додано.`)
      onSaved?.(result)
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const text = (name: string) => {
      const value = String(form.get(name) ?? '').trim()
      return value === '' ? null : value
    }
    const number = (name: string) => {
      const value = text(name)
      return value === null ? null : Number(value)
    }

    save.mutate({
      number: text('number') ?? '',
      floor: number('floor'),
      roomCategoryId: text('roomCategoryId') ?? '',
      capacity: number('capacity'),
      amenities: text('amenities'),
      notes: text('notes'),
    })
  }

  const error = (name: string) => fieldError(save.error, name)
  const named = ['number', 'floor', 'roomCategoryId', 'capacity', 'amenities', 'notes', 'hotelId']
  return (
    <Dialog title={room ? `Номер ${room.number}: характеристики` : 'Новий номер'} onClose={onClose} wide>
      <form className="form-grid" onSubmit={submit} noValidate>
        <div className="field-wide">
          <ErrorAlert error={named.some((name) => error(name)) ? null : save.error} />
        </div>
        <Field label="Номер на дверях" error={error('number')}>
          {(props) => <input {...props} name="number" maxLength={16} defaultValue={room?.number ?? ''} required />}
        </Field>
        <Field label="Поверх" error={error('floor')}>
          {(props) => <input {...props} name="floor" type="number" defaultValue={room?.floor ?? ''} required />}
        </Field>
        <Field label="Категорія" error={error('roomCategoryId')}>
          {(props) => (
            <select {...props} name="roomCategoryId" defaultValue={room?.roomCategoryId ?? ''} required>
              <option value="">Оберіть категорію</option>
              {categories.data?.map((category) => (
                <option key={category.id} value={category.id}>
                  {category.name} (до {category.capacity} гостей)
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field
          label="Місткість"
          error={error('capacity')}
          hint={room ? 'Не менша за місткість категорії.' : 'Порожньо — як у категорії.'}
        >
          {(props) => <input {...props} name="capacity" type="number" min={1} defaultValue={room?.capacity ?? ''} />}
        </Field>
        <Field label="Зручності" error={error('amenities')} wide hint="Через кому: кондиціонер, сейф, балкон.">
          {(props) => <input {...props} name="amenities" maxLength={1000} defaultValue={room?.amenities ?? ''} />}
        </Field>
        <Field label="Примітки" error={error('notes')} wide>
          {(props) => <textarea {...props} name="notes" maxLength={2000} defaultValue={room?.notes ?? ''} />}
        </Field>
        <div className="form-actions field-wide">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-primary" disabled={save.isPending}>
            {room ? 'Зберегти' : 'Додати номер'}
          </button>
        </div>
      </form>
    </Dialog>
  )
}
