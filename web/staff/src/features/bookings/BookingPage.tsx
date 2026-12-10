import { useMutation, useQuery } from '@tanstack/react-query'
import { useMemo, useState, type ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import { api, unwrap } from '../../api/client'
import { useRefresh } from '../../api/invalidate'
import { useRoomCategories } from '../../api/lookups'
import type { Booking, Stay } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { bookingSourceNames, formatDate, formatDateTime, formatMoney, nightsWord, todayIso } from '../../format'
import { Badge, ErrorAlert, Loading, PageHeader } from '../../ui/controls'
import { useToast } from '../../ui/toasts'
import { InvoicePanel } from '../billing/InvoicePanel'
import { CheckInDialog } from '../frontdesk/CheckInDialog'
import { CheckOutDialog } from '../frontdesk/CheckOutDialog'
import { CancelBookingDialog, EditBookingDialog } from './BookingDialogs'
import { BookingStatusBadge } from './BookingStatusBadge'
import { describe, historyEventNames, letterStatusNames, letterTypeNames } from './history'

function Detail({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  )
}

type Open = 'edit' | 'cancel' | 'checkIn' | 'checkOut' | null

/**
 * The card of a booking (FR-16, FR-17): details, nights with prices, the invoice, the history of changes and the
 * letters to the guest. The actions follow the status and the role: confirm, change, cancel, check in or out.
 */
export function BookingPage() {
  const { id = '' } = useParams()
  const user = useUser()
  const refresh = useRefresh()
  const toast = useToast()
  const categories = useRoomCategories()
  const [open, setOpen] = useState<Open>(null)
  const [stay, setStay] = useState<Stay | null>(null)
  const [eventType, setEventType] = useState('')

  const booking = useQuery({
    queryKey: ['bookings', id],
    queryFn: () => unwrap(api.GET('/api/v1/bookings/{id}', { params: { path: { id } } })),
  })

  const confirm = useMutation({
    mutationFn: () => unwrap(api.POST('/api/v1/bookings/{id}/confirm', { params: { path: { id } } })),
    onSuccess: async (result) => {
      await refresh('bookings', 'front-desk')
      toast(`Бронювання № ${result.number} підтверджено.`)
    },
  })

  // Check-in and check-out work with the stay of the front desk: the guest's document and the invoice balance.
  const openStay = useMutation({
    mutationFn: () => unwrap(api.GET('/api/v1/front-desk/bookings/{id}', { params: { path: { id } } })),
    onSuccess: (result) => setStay(result),
  })

  const categoryNames = useMemo(
    () => new Map((categories.data ?? []).map((category) => [category.id, category.name])),
    [categories.data],
  )

  if (booking.isPending) {
    return <Loading />
  }

  if (booking.isError) {
    return <ErrorAlert error={booking.error} />
  }

  const data: Booking = booking.data
  const editable = (data.status === 'New' || data.status === 'Confirmed') && allows(user.role, 'editBookings')
  const today = todayIso()
  const mayCheckIn = data.status === 'Confirmed' && data.checkInDate <= today && allows(user.role, 'checkIn')
  const mayCheckOut = data.status === 'CheckedIn' && allows(user.role, 'checkOut')

  function show(next: Open) {
    confirm.reset()
    openStay.reset()
    setOpen(next)
  }

  function startStay(next: 'checkIn' | 'checkOut') {
    show(next)
    openStay.mutate()
  }

  function close() {
    setOpen(null)
    setStay(null)
  }

  return (
    <section>
      <p className="muted small">
        <Link to="/bookings">← Бронювання</Link>
      </p>
      <PageHeader title={`Бронювання № ${data.number}`}>
        <BookingStatusBadge status={data.status} />
        {data.status === 'New' && editable ? (
          <button type="button" className="btn btn-primary" disabled={confirm.isPending} onClick={() => confirm.mutate()}>
            Підтвердити
          </button>
        ) : null}
        {mayCheckIn ? (
          <button type="button" className="btn btn-primary" onClick={() => startStay('checkIn')}>
            Заселити
          </button>
        ) : null}
        {mayCheckOut ? (
          <button type="button" className="btn btn-primary" onClick={() => startStay('checkOut')}>
            Виселити
          </button>
        ) : null}
        {editable ? (
          <>
            <button type="button" className="btn" onClick={() => show('edit')}>
              Змінити
            </button>
            <button type="button" className="btn btn-danger" onClick={() => show('cancel')}>
              Скасувати
            </button>
          </>
        ) : null}
      </PageHeader>
      <ErrorAlert error={confirm.error ?? openStay.error} />

      <div className="columns">
        <div>
          <div className="card">
            <dl className="details">
              <Detail label="Гість">
                {data.guestName}
                {data.guestPhone ? <div className="muted small">{data.guestPhone}</div> : null}
                {data.guestEmail ? <div className="muted small">{data.guestEmail}</div> : null}
              </Detail>
              {data.corporateClientName ? <Detail label="Корпоративний клієнт">{data.corporateClientName}</Detail> : null}
              <Detail label="Готель">{data.hotelName}</Detail>
              <Detail label="Категорія">{data.roomCategoryName}</Detail>
              <Detail label="Проживання">
                {formatDate(data.checkInDate)} – {formatDate(data.checkOutDate)}
                <div className="muted small">
                  {data.nightCount} {nightsWord(data.nightCount)}
                </div>
              </Detail>
              <Detail label="Гостей">{data.guestsCount}</Detail>
              <Detail label="Вартість">{formatMoney(data.totalPrice)}</Detail>
              <Detail label="Джерело">{bookingSourceNames[data.source]}</Detail>
              <Detail label="Безкоштовне скасування до">{formatDateTime(data.freeCancellationUntilUtc)}</Detail>
              <Detail label="Створено">{formatDateTime(data.createdAtUtc)}</Detail>
              {data.checkedInAtUtc ? <Detail label="Заселено">{formatDateTime(data.checkedInAtUtc)}</Detail> : null}
              {data.checkedOutAtUtc ? <Detail label="Виселено">{formatDateTime(data.checkedOutAtUtc)}</Detail> : null}
              {data.wishes ? <Detail label="Побажання">{data.wishes}</Detail> : null}
              {data.cancellationReason ? <Detail label="Причина скасування">{data.cancellationReason}</Detail> : null}
            </dl>
          </div>

          {allows(user.role, 'viewInvoices') ? (
            <InvoicePanel
              bookingId={data.id}
              prepayment={['New', 'Confirmed'].includes(data.status) ? data.totalPrice : undefined}
            />
          ) : null}

          <div className="section">
            <h2>Ночі</h2>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Ніч</th>
                    <th className="num">Ціна</th>
                  </tr>
                </thead>
                <tbody>
                  {data.nights.map((night) => (
                    <tr key={night.night}>
                      <td>з {formatDate(night.night)}</td>
                      <td className="num">{formatMoney(night.price)}</td>
                    </tr>
                  ))}
                </tbody>
                <tfoot>
                  <tr>
                    <td>Разом</td>
                    <td className="num">{formatMoney(data.totalPrice)}</td>
                  </tr>
                </tfoot>
              </table>
            </div>
          </div>
        </div>

        <div>
          <div className="card">
            <div className="section-head">
              <h2>Історія</h2>
              <select
                className="select-inline"
                aria-label="Тип події"
                value={eventType}
                onChange={(event) => setEventType(event.target.value)}
              >
                <option value="">Усі події</option>
                {Object.entries(historyEventNames).map(([value, name]) => (
                  <option key={value} value={value}>
                    {name}
                  </option>
                ))}
              </select>
            </div>
            <ol className="timeline">
              {data.history
                .filter((entry) => !eventType || entry.eventType === eventType)
                .map((entry, index) => (
                  <li key={index}>
                    <div>{describe(entry, categoryNames)}</div>
                    <div className="muted small">
                      {formatDateTime(entry.occurredAtUtc)} · {entry.authorName}
                      {entry.comment && entry.eventType !== 'PaymentRecorded' ? ` · ${entry.comment}` : ''}
                    </div>
                  </li>
                ))}
            </ol>
          </div>
          <div className="card section">
            <h2>Листи гостю</h2>
            {data.letters.length === 0 ? (
              <p className="muted">Листів немає.</p>
            ) : (
              <ul className="timeline">
                {data.letters.map((letter, index) => (
                  <li key={index}>
                    <div>
                      {letterTypeNames[letter.type] ?? letter.type}{' '}
                      <Badge tone={letter.status === 'Sent' ? 'success' : letter.status === 'Failed' ? 'danger' : 'warning'}>
                        {letterStatusNames[letter.status] ?? letter.status}
                      </Badge>
                    </div>
                    <div className="muted small">
                      {letter.sentAtUtc ? `надіслано ${formatDateTime(letter.sentAtUtc)}` : `створено ${formatDateTime(letter.createdAtUtc)}`}
                      {letter.attemptCount > 1 ? ` · спроб: ${letter.attemptCount}` : ''}
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </div>
      </div>

      {open === 'edit' ? <EditBookingDialog booking={data} onClose={close} /> : null}
      {open === 'cancel' ? <CancelBookingDialog booking={data} onClose={close} /> : null}
      {open === 'checkIn' && stay ? <CheckInDialog stay={stay} onClose={close} /> : null}
      {open === 'checkOut' && stay ? <CheckOutDialog stay={stay} today={today} onClose={close} /> : null}
    </section>
  )
}
