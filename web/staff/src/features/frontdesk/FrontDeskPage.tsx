import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router'
import { api, unwrap } from '../../api/client'
import type { RoomStatus, Stay } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { formatDate, formatMoney, roomStatusNames } from '../../format'
import { Badge, Empty, ErrorAlert, Loading, PageHeader } from '../../ui/controls'
import { CheckInDialog } from './CheckInDialog'
import { CheckOutDialog } from './CheckOutDialog'

const statusOrder: RoomStatus[] = ['Free', 'Reserved', 'Occupied', 'Dirty', 'OutOfOrder']

function matches(stay: Stay, text: string): boolean {
  const query = text.trim().toLowerCase()
  return (
    query === '' ||
    stay.guestName.toLowerCase().includes(query) ||
    String(stay.bookingNumber) === query ||
    (stay.roomNumber ?? '') === query
  )
}

interface StayTableProps {
  stays: Stay[]
  empty: string
  action?: { label: string; run: (stay: Stay) => void }
}

function StayTable({ stays, empty, action }: StayTableProps) {
  if (stays.length === 0) {
    return <Empty>{empty}</Empty>
  }

  return (
    <div className="table-wrap">
      <table>
        <thead>
          <tr>
            <th>№</th>
            <th>Гість</th>
            <th>Категорія</th>
            <th>Номер</th>
            <th>Проживання</th>
            <th className="num">Гостей</th>
            <th className="num">До сплати</th>
            {action ? <th aria-label="Дія" /> : null}
          </tr>
        </thead>
        <tbody>
          {stays.map((stay) => (
            <tr key={stay.bookingId}>
              <td>
                <Link to={`/bookings/${stay.bookingId}`}>{stay.bookingNumber}</Link>
              </td>
              <td>
                {stay.guestName}
                {stay.guestHasDocument ? null : (
                  <>
                    {' '}
                    <Badge tone="warning">без документа</Badge>
                  </>
                )}
              </td>
              <td>{stay.roomCategoryName}</td>
              <td>
                {stay.roomNumber ?? (stay.hasReadyRoom === null ? '—' : null)}
                {stay.roomNumber === null && stay.hasReadyRoom === true ? <Badge tone="success">номер готовий</Badge> : null}
                {stay.roomNumber === null && stay.hasReadyRoom === false ? (
                  <Badge tone="warning">готового номера немає</Badge>
                ) : null}
              </td>
              <td className="nowrap">
                {formatDate(stay.checkInDate)} – {formatDate(stay.checkOutDate)}
              </td>
              <td className="num">{stay.guestsCount}</td>
              <td className="num">{stay.invoice ? formatMoney(stay.invoice.balance) : '—'}</td>
              {action ? (
                <td className="actions-cell">
                  <button type="button" className="btn btn-small btn-primary" onClick={() => action.run(stay)}>
                    {action.label}
                  </button>
                </td>
              ) : null}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/**
 * The front desk of the hotel for today (UC-12, UC-13): arrivals, departures, guests in house and rooms by status.
 * Check-in and check-out start from here in two actions; «/» moves to the search (NFR-11).
 */
export function FrontDeskPage() {
  const user = useUser()
  const [search, setSearch] = useState('')
  const [checkingIn, setCheckingIn] = useState<Stay | null>(null)
  const [checkingOut, setCheckingOut] = useState<Stay | null>(null)

  const dashboard = useQuery({
    queryKey: ['front-desk', 'dashboard'],
    queryFn: () => unwrap(api.GET('/api/v1/front-desk/dashboard')),
    refetchInterval: 60_000,
  })

  if (dashboard.isPending) {
    return <Loading />
  }

  if (dashboard.isError) {
    return <ErrorAlert error={dashboard.error} />
  }

  const data = dashboard.data
  const checkIn = allows(user.role, 'checkIn') ? { label: 'Заселити', run: setCheckingIn } : undefined
  const checkOut = allows(user.role, 'checkOut') ? { label: 'Виселити', run: setCheckingOut } : undefined
  return (
    <section>
      <PageHeader title={`Рецепція · ${formatDate(data.today)}`}>
        <input
          type="search"
          className="search"
          data-search
          aria-label="Пошук гостя"
          placeholder="Прізвище, № бронювання або номер (/)"
          value={search}
          onChange={(event) => setSearch(event.target.value)}
        />
        {allows(user.role, 'editBookings') ? (
          <Link to="/bookings/new" className="btn btn-primary">
            Нове бронювання
          </Link>
        ) : null}
      </PageHeader>

      <div className="tiles">
        {statusOrder.map((status) => (
          <Link key={status} to={`/rooms?status=${status}`} className={`tile tile-link room-${status}`}>
            <div className="tile-label">{roomStatusNames[status]}</div>
            <div className="tile-value">{data.roomsByStatus[status] ?? 0}</div>
          </Link>
        ))}
      </div>

      <div className="section">
        <h2>Заїзди · {data.arrivals.length}</h2>
        <StayTable stays={data.arrivals.filter((s) => matches(s, search))} empty="Заїздів більше немає." action={checkIn} />
      </div>
      <div className="section">
        <h2>Виїзди · {data.departures.length}</h2>
        <StayTable
          stays={data.departures.filter((s) => matches(s, search))}
          empty="Виїздів більше немає."
          action={checkOut}
        />
      </div>
      <div className="section">
        <h2>Проживають · {data.inHouse.length}</h2>
        <StayTable stays={data.inHouse.filter((s) => matches(s, search))} empty="Гостей немає." action={checkOut} />
      </div>

      {checkingIn ? <CheckInDialog stay={checkingIn} onClose={() => setCheckingIn(null)} /> : null}
      {checkingOut ? (
        <CheckOutDialog stay={checkingOut} today={data.today} onClose={() => setCheckingOut(null)} />
      ) : null}
    </section>
  )
}
