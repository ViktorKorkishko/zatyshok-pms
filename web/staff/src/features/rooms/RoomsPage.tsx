import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { useHotelRooms, useHotels, useRoomCategories } from '../../api/lookups'
import type { Room, RoomStatus } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { roomStatusNames } from '../../format'
import { Empty, ErrorAlert, Field, Loading, PageHeader } from '../../ui/controls'
import { HotelSelect } from '../../ui/HotelSelect'
import { RoomDialog } from './RoomDialog'
import { RoomFormDialog } from './RoomFormDialog'

const statuses: RoomStatus[] = ['Free', 'Reserved', 'Occupied', 'Dirty', 'OutOfOrder']

function byFloor(rooms: Room[]): [number, Room[]][] {
  const floors = new Map<number, Room[]>()
  rooms.forEach((room) => floors.set(room.floor, [...(floors.get(room.floor) ?? []), room]))
  return [...floors.entries()].sort(([a], [b]) => a - b)
}

/**
 * Rooms of the hotel by floor and state (Free, Reserved, Occupied, needs cleaning, out of order): the front desk sees
 * which rooms are ready, the housekeeping which ones wait for it. The state comes from the URL, so the tiles of the
 * front desk open the list already filtered.
 */
export function RoomsPage() {
  const user = useUser()
  const hotels = useHotels()
  const categories = useRoomCategories()
  const [params, setParams] = useSearchParams()
  const [selected, setSelected] = useState<Room | null>(null)
  const [adding, setAdding] = useState(false)
  const status = params.get('status') as RoomStatus | null
  const categoryId = params.get('category') ?? ''
  const inactive = params.get('inactive') === '1'
  // An employee of a hotel sees their hotel; the administrator of the network picks one, the first by default.
  const hotelId = user.hotelId ? undefined : (params.get('hotel') ?? hotels.data?.[0]?.id)
  const rooms = useHotelRooms(hotelId, { isActive: !inactive, enabled: Boolean(user.hotelId || hotelId) })

  function update(changes: Record<string, string>) {
    const next = new URLSearchParams(params)
    Object.entries(changes).forEach(([key, value]) => (value ? next.set(key, value) : next.delete(key)))
    setParams(next, { replace: true })
  }

  const inCategory = (rooms.data ?? []).filter((room) => !categoryId || room.roomCategoryId === categoryId)
  const shown = inCategory.filter((room) => inactive || !status || room.status === status)
  const count = (value: RoomStatus) => inCategory.filter((room) => room.status === value).length
  return (
    <section>
      <PageHeader title="Номери">
        {allows(user.role, 'manageRooms') ? (
          <button type="button" className="btn btn-primary" onClick={() => setAdding(true)} disabled={!(user.hotelId ?? hotelId)}>
            Додати номер
          </button>
        ) : null}
      </PageHeader>
      <div className="filters">
        {user.hotelId ? null : (
          <Field label="Готель">
            {(props) => <HotelSelect {...props} value={hotelId ?? ''} onChange={(hotel) => update({ hotel })} />}
          </Field>
        )}
        <Field label="Категорія">
          {(props) => (
            <select {...props} value={categoryId} onChange={(event) => update({ category: event.target.value })}>
              <option value="">Усі</option>
              {categories.data?.map((category) => (
                <option key={category.id} value={category.id}>
                  {category.name}
                </option>
              ))}
            </select>
          )}
        </Field>
        {allows(user.role, 'switchRoomService') ? (
          <label className="check">
            <input
              type="checkbox"
              checked={inactive}
              onChange={(event) => update({ inactive: event.target.checked ? '1' : '', status: '' })}
            />
            Деактивовані номери
          </label>
        ) : null}
      </div>
      {inactive ? null : (
        <div className="chips" role="group" aria-label="Стан номера">
          <button type="button" className="chip" aria-pressed={!status} onClick={() => update({ status: '' })}>
            Усі · {inCategory.length}
          </button>
          {statuses.map((value) => (
            <button
              key={value}
              type="button"
              className="chip"
              aria-pressed={status === value}
              onClick={() => update({ status: status === value ? '' : value })}
            >
              {roomStatusNames[value]} · {count(value)}
            </button>
          ))}
        </div>
      )}
      {rooms.isPending && rooms.fetchStatus !== 'idle' ? <Loading /> : null}
      <ErrorAlert error={rooms.error} />
      {rooms.data && shown.length === 0 ? (
        <Empty>{inactive ? 'Деактивованих номерів немає.' : 'Номерів у цьому стані немає.'}</Empty>
      ) : null}
      {byFloor(shown).map(([floor, onFloor]) => (
        <div key={floor} className="section">
          <h2>Поверх {floor}</h2>
          <div className="room-grid">
            {onFloor.map((room) => (
              <button
                key={room.id}
                type="button"
                className={`room-card room-${room.status}${room.isActive ? '' : ' room-inactive'}`}
                onClick={() => setSelected(room)}
              >
                <strong>{room.number}</strong>
                <div className="small">{room.roomCategoryName}</div>
                <div className="small muted">{room.isActive ? roomStatusNames[room.status] : 'Деактивований'}</div>
                {room.notes ? <div className="small muted">є примітки</div> : null}
              </button>
            ))}
          </div>
        </div>
      ))}
      {selected ? <RoomDialog room={selected} onClose={() => setSelected(null)} /> : null}
      {adding ? <RoomFormDialog hotelId={user.hotelId ?? hotelId} onClose={() => setAdding(false)} /> : null}
    </section>
  )
}
