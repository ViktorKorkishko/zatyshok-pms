import { useMutation, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent, type ReactNode } from 'react'
import { useNavigate } from 'react-router'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import type { BookingSource, CategoryAvailability, Guest } from '../../api/types'
import { Roles } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { addDays, bookingSourceNames, formatDate, formatMoney, nightsWord, todayIso } from '../../format'
import { Empty, ErrorAlert, Field, Loading, Notice, PageHeader } from '../../ui/controls'
import { HotelSelect } from '../../ui/HotelSelect'
import { useToast } from '../../ui/toasts'
import { GuestFormDialog } from '../guests/GuestFormDialog'
import { guestQuery } from '../guests/guestQuery'

interface Stay {
  hotelId: string
  checkIn: string
  checkOut: string
  guests: number
}

function Step({ number, title, done, children }: { number: number; title: string; done: boolean; children: ReactNode }) {
  return (
    <div className="card step">
      <h2 className="step-title">
        <span className={done ? 'step-number step-done' : 'step-number'}>{done ? '✓' : number}</span>
        {title}
      </h2>
      {children}
    </div>
  )
}

/**
 * A booking by the operator (FR-12, UC-05): free categories for the dates, the guest (found or new), the source.
 * The booking stays «new» until the guest confirms it (a prepayment, a letter), unless the operator marks it
 * confirmed at once (FR-13).
 */
export function NewBookingPage() {
  const user = useUser()
  const navigate = useNavigate()
  const refresh = useRefresh()
  const toast = useToast()
  const today = todayIso()

  const [stay, setStay] = useState<Stay | null>(null)
  const [category, setCategory] = useState<CategoryAvailability | null>(null)
  const [guestText, setGuestText] = useState('')
  const [guest, setGuest] = useState<Guest | null>(null)
  const [addingGuest, setAddingGuest] = useState(false)
  const [hotelId, setHotelId] = useState(user.hotelId ?? '')

  const availability = useQuery({
    queryKey: ['availability', stay],
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/availability', {
          params: { query: { hotelId: stay!.hotelId, checkIn: stay!.checkIn, checkOut: stay!.checkOut, guests: stay!.guests } },
        }),
      ),
    enabled: stay !== null,
    staleTime: 0,
  })

  const guests = useQuery({
    queryKey: ['guests', 'search', guestText],
    queryFn: () => unwrap(api.GET('/api/v1/guests', { params: { query: { ...guestQuery(guestText), pageSize: 10 } } })),
    enabled: guestText.trim().length > 1,
  })

  const create = useMutation({
    mutationFn: (details: { source: BookingSource; wishes: string | null; confirmedByGuest: boolean }) =>
      unwrap(
        api.POST('/api/v1/bookings', {
          body: {
            hotelId: stay!.hotelId,
            roomCategoryId: category!.roomCategoryId,
            guestId: guest!.id,
            checkIn: stay!.checkIn,
            checkOut: stay!.checkOut,
            guestsCount: stay!.guests,
            ...details,
          },
        }),
      ),
    onSuccess: async (booking) => {
      await refresh('bookings', 'front-desk')
      toast(`Бронювання № ${booking.number} створено.`)
      navigate(`/bookings/${booking.id}`)
    },
  })

  function searchRooms(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    setCategory(null)
    setStay({
      hotelId,
      checkIn: String(form.get('checkIn')),
      checkOut: String(form.get('checkOut')),
      guests: Number(form.get('guests')),
    })
  }

  function searchGuests(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setGuestText(String(new FormData(event.currentTarget).get('guest') ?? ''))
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const wishes = String(form.get('wishes') ?? '').trim()
    create.mutate({
      source: form.get('source') as BookingSource,
      wishes: wishes || null,
      confirmedByGuest: form.get('confirmed') === 'on',
    })
  }

  const hotel = availability.data?.hotels[0]
  const nights = availability.data?.nightCount ?? 0
  return (
    <section>
      <PageHeader title="Нове бронювання" />

      <Step number={1} title="Дати і гості" done={category !== null}>
        <form className="filters" onSubmit={searchRooms}>
          {user.hotelId ? null : (
            <Field label="Готель">
              {(props) => <HotelSelect {...props} value={hotelId} onChange={setHotelId} required />}
            </Field>
          )}
          <Field label="Заїзд">
            {(props) => <input {...props} name="checkIn" type="date" min={today} defaultValue={today} required autoFocus />}
          </Field>
          <Field label="Виїзд">
            {(props) => <input {...props} name="checkOut" type="date" min={addDays(today, 1)} defaultValue={addDays(today, 1)} required />}
          </Field>
          <Field label="Гостей">
            {(props) => <input {...props} name="guests" type="number" min={1} max={10} defaultValue={1} required />}
          </Field>
          <button type="submit" className="btn btn-primary" disabled={!hotelId}>
            Знайти номери
          </button>
        </form>
        {availability.isFetching ? <Loading label="Шукаємо вільні номери…" /> : null}
        <ErrorAlert error={availability.error} />
        {hotel && hotel.categories.length === 0 ? <Empty>На ці дати вільних номерів для такої кількості гостей немає.</Empty> : null}
        {hotel && hotel.categories.length > 0 && !category ? (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Категорія</th>
                  <th className="num">Місць</th>
                  <th className="num">Вільно</th>
                  <th className="num">
                    Вартість за {nights} {nightsWord(nights)}
                  </th>
                  <th aria-label="Дія" />
                </tr>
              </thead>
              <tbody>
                {hotel.categories.map((option) => (
                  <tr key={option.roomCategoryId}>
                    <td>
                      <strong>{option.name}</strong>
                      {option.amenities.length > 0 ? <div className="muted small">{option.amenities.join(', ')}</div> : null}
                    </td>
                    <td className="num">{option.capacity}</td>
                    <td className="num">{option.availableRooms}</td>
                    <td className="num">{formatMoney(option.totalPrice)}</td>
                    <td className="actions-cell">
                      <button type="button" className="btn btn-small btn-primary" onClick={() => setCategory(option)}>
                        Обрати
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
        {category && stay ? (
          <div className="choice">
            <span>
              <strong>{category.name}</strong> · {formatDate(stay.checkIn)} – {formatDate(stay.checkOut)} · гостей:{' '}
              {stay.guests} · {formatMoney(category.totalPrice)}
            </span>
            <button type="button" className="btn btn-small" onClick={() => setCategory(null)}>
              Змінити
            </button>
          </div>
        ) : null}
      </Step>

      {category ? (
        <Step number={2} title="Гість" done={guest !== null}>
          {guest ? (
            <div className="choice">
              <span>
                <strong>{guest.fullName}</strong>
                {guest.phone ? ` · ${guest.phone}` : ''}
                {guest.email ? ` · ${guest.email}` : ''}
              </span>
              <button type="button" className="btn btn-small" onClick={() => setGuest(null)}>
                Інший гість
              </button>
            </div>
          ) : (
            <>
              <div className="filters">
                <form onSubmit={searchGuests} className="field field-search" role="search">
                  <label htmlFor="guest-find">Прізвище, телефон або пошта</label>
                  <input id="guest-find" name="guest" type="search" autoFocus placeholder="Enter — шукати" />
                </form>
                <button type="button" className="btn" onClick={() => setAddingGuest(true)}>
                  Новий гість
                </button>
              </div>
              {guests.isFetching ? <Loading /> : null}
              {guests.data && guests.data.items.length === 0 ? <Empty>Нікого не знайдено. Додайте нового гостя.</Empty> : null}
              {guests.data && guests.data.items.length > 0 ? (
                <ul className="option-list">
                  {guests.data.items.map((found) => (
                    <li key={found.id}>
                      <button type="button" className="btn btn-block choice" onClick={() => setGuest(found)}>
                        <span>
                          <strong>{found.fullName}</strong> {found.phone ?? ''} {found.email ?? ''}
                        </span>
                        <span className="muted small">{found.hasDocument ? 'документ є' : 'без документа'}</span>
                      </button>
                    </li>
                  ))}
                </ul>
              ) : null}
            </>
          )}
        </Step>
      ) : null}

      {category && guest ? (
        <Step number={3} title="Підтвердження" done={false}>
          <form className="form-grid" onSubmit={submit}>
            <div className="field-wide">
              <ErrorAlert error={create.error} />
              {fieldError(create.error, 'checkIn') ? <Notice tone="warning">{fieldError(create.error, 'checkIn')}</Notice> : null}
            </div>
            <Field label="Джерело">
              {(props) => (
                <select {...props} name="source" defaultValue={user.role === Roles.Receptionist ? 'WalkIn' : 'Phone'}>
                  {Object.entries(bookingSourceNames)
                    .filter(([value]) => value !== 'Portal')
                    .map(([value, name]) => (
                      <option key={value} value={value}>
                        {name}
                      </option>
                    ))}
                </select>
              )}
            </Field>
            <Field label="Побажання" wide>
              {(props) => <textarea {...props} name="wishes" maxLength={1000} />}
            </Field>
            <label className="check field-wide">
              <input type="checkbox" name="confirmed" defaultChecked={user.role === Roles.Receptionist} />
              Гість уже підтвердив бронювання (передоплата, лист або особисто) — одразу «підтверджене»
            </label>
            <div className="form-actions field-wide">
              <button type="submit" className="btn btn-primary" disabled={create.isPending}>
                Створити бронювання на {formatMoney(category.totalPrice)}
              </button>
            </div>
          </form>
        </Step>
      ) : null}

      {addingGuest ? <GuestFormDialog onClose={() => setAddingGuest(false)} onSaved={setGuest} /> : null}
    </section>
  )
}
