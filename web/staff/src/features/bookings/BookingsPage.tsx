import { keepPreviousData, useQuery } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { api, unwrap } from '../../api/client'
import type { BookingStatus } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { bookingSourceNames, bookingStatusNames, formatDate, formatMoney } from '../../format'
import { Empty, ErrorAlert, Field, Loading, PageHeader, Pager } from '../../ui/controls'
import { HotelSelect } from '../../ui/HotelSelect'
import { BookingStatusBadge } from './BookingStatusBadge'

/**
 * Bookings of the hotel (of the network for the reservation department, FR-16): search by the number or the last
 * name of the guest, by status and dates of arrival. The filters live in the address, so «Back» keeps them.
 */
export function BookingsPage() {
  const user = useUser()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const text = params.get('q') ?? ''
  const status = (params.get('status') ?? '') as BookingStatus | ''
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const hotelId = params.get('hotel') ?? ''
  const page = Number(params.get('page') ?? 1)
  const number = /^\d+$/.test(text.trim()) ? Number(text.trim()) : undefined

  const bookings = useQuery({
    queryKey: ['bookings', 'list', { text, status, from, to, hotelId, page }],
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/bookings', {
          params: {
            query: {
              number,
              guestLastName: number === undefined && text.trim() ? text.trim() : undefined,
              status: status || undefined,
              checkInFrom: from || undefined,
              checkInTo: to || undefined,
              hotelId: hotelId || undefined,
              page,
              pageSize: 25,
            },
          },
        }),
      ),
    placeholderData: keepPreviousData,
  })

  function update(changes: Record<string, string>) {
    const next = new URLSearchParams(params)
    Object.entries(changes).forEach(([key, value]) => (value ? next.set(key, value) : next.delete(key)))
    if (!('page' in changes)) {
      next.delete('page')
    }

    setParams(next, { replace: true })
  }

  function search(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    update({ q: String(new FormData(event.currentTarget).get('q') ?? '') })
  }

  return (
    <section>
      <PageHeader title="Бронювання">
        {allows(user.role, 'editBookings') ? (
          <Link to="/bookings/new" className="btn btn-primary">
            Нове бронювання
          </Link>
        ) : null}
      </PageHeader>
      <div className="filters">
        <form onSubmit={search} className="field field-search" role="search">
          <label htmlFor="booking-search">№ бронювання або прізвище</label>
          <input id="booking-search" name="q" type="search" defaultValue={text} data-search placeholder="Enter — шукати" />
        </form>
        <Field label="Статус">
          {(props) => (
            <select {...props} value={status} onChange={(event) => update({ status: event.target.value })}>
              <option value="">Усі</option>
              {Object.entries(bookingStatusNames).map(([value, name]) => (
                <option key={value} value={value}>
                  {name}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Заїзд від">
          {(props) => <input {...props} type="date" value={from} onChange={(event) => update({ from: event.target.value })} />}
        </Field>
        <Field label="Заїзд до">
          {(props) => <input {...props} type="date" value={to} onChange={(event) => update({ to: event.target.value })} />}
        </Field>
        {user.hotelId ? null : (
          <Field label="Готель">
            {(props) => (
              <HotelSelect {...props} value={hotelId} onChange={(hotel) => update({ hotel })} allLabel="Усі готелі" />
            )}
          </Field>
        )}
      </div>

      {bookings.isPending ? <Loading /> : null}
      <ErrorAlert error={bookings.error} />
      {bookings.data && bookings.data.items.length === 0 ? <Empty>Бронювань не знайдено.</Empty> : null}
      {bookings.data && bookings.data.items.length > 0 ? (
        <>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>№</th>
                  <th>Статус</th>
                  <th>Гість</th>
                  {user.hotelId ? null : <th>Готель</th>}
                  <th>Категорія</th>
                  <th>Проживання</th>
                  <th className="num">Гостей</th>
                  <th>Джерело</th>
                  <th className="num">Вартість</th>
                </tr>
              </thead>
              <tbody>
                {bookings.data.items.map((booking) => (
                  <tr key={booking.id} className="row-link" onClick={() => navigate(`/bookings/${booking.id}`)}>
                    <td>
                      <Link to={`/bookings/${booking.id}`} onClick={(event) => event.stopPropagation()}>
                        {booking.number}
                      </Link>
                    </td>
                    <td>
                      <BookingStatusBadge status={booking.status} />
                    </td>
                    <td>
                      {booking.guestName}
                      {booking.corporateClientName ? <div className="muted small">{booking.corporateClientName}</div> : null}
                    </td>
                    {user.hotelId ? null : <td>{booking.hotelName}</td>}
                    <td>{booking.roomCategoryName}</td>
                    <td className="nowrap">
                      {formatDate(booking.checkInDate)} – {formatDate(booking.checkOutDate)}
                    </td>
                    <td className="num">{booking.guestsCount}</td>
                    <td>{bookingSourceNames[booking.source]}</td>
                    <td className="num">{formatMoney(booking.totalPrice)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager
            page={bookings.data.page}
            totalPages={bookings.data.totalPages}
            totalCount={bookings.data.totalCount}
            onPage={(next) => update({ page: String(next) })}
          />
        </>
      ) : null}
    </section>
  )
}
