import { useMutation, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { useRefresh } from '../../api/invalidate'
import type { Stay } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { addDays, formatDate, formatMoney } from '../../format'
import { ErrorAlert, Loading, Notice } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'
import { PaymentDialog } from '../billing/PaymentDialog'

interface CheckOutDialogProps {
  stay: Stay
  /** The current date of the hotel, from the dashboard: an earlier check-out date means an early departure. */
  today: string
  onClose: () => void
}

/**
 * Check-out (FR-20, UC-13): the invoice is closed, the room becomes dirty and a cleaning task appears. An unpaid
 * balance is paid here; only the hotel manager may let the guest leave with a debt (UC-13 A2). An early departure
 * recounts the invoice for the nights stayed, unless the hotel keeps them (UC-13 A1).
 */
export function CheckOutDialog({ stay, today, onClose }: CheckOutDialogProps) {
  const user = useUser()
  const refresh = useRefresh()
  const toast = useToast()
  const [paying, setPaying] = useState(false)

  // The balance as it is now: a payment in this dialog changes it.
  const current = useQuery({
    queryKey: ['front-desk', 'stay', stay.bookingId],
    queryFn: () => unwrap(api.GET('/api/v1/front-desk/bookings/{id}', { params: { path: { id: stay.bookingId } } })),
    initialData: stay,
    staleTime: 0,
  })

  const checkOut = useMutation({
    mutationFn: (body: { confirmDebt: boolean; keepUnusedNights: boolean }) =>
      unwrap(
        api.POST('/api/v1/front-desk/bookings/{id}/check-out', { params: { path: { id: stay.bookingId } }, body }),
      ),
    onSuccess: async (result) => {
      await refresh('front-desk', 'bookings', 'rooms', 'invoices', 'tasks')
      const refund = result.invoice && result.invoice.balance < 0 ? ` Поверніть гостю ${formatMoney(-result.invoice.balance)}.` : ''
      toast(`${result.guestName} виселено, номер ${result.roomNumber} чекає прибирання.${refund}`)
      onClose()
    },
  })

  const invoice = current.data.invoice
  const balance = invoice?.balance ?? 0
  // As the API counts it: the night that begins today is not used, but a guest who leaves on the arrival day pays the
  // first one.
  const lastCheckOut = today > stay.checkInDate ? today : addDays(stay.checkInDate, 1)
  const leavesEarly = lastCheckOut < stay.checkOutDate
  const mayConfirmDebt = allows(user.role, 'confirmDebt')

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    checkOut.mutate({ confirmDebt: form.get('confirmDebt') === 'on', keepUnusedNights: form.get('keepUnusedNights') === 'on' })
  }

  return (
    <Dialog title={`Виселення: ${stay.guestName}`} onClose={onClose}>
      <p className="muted">
        Номер {stay.roomNumber} · бронювання № {stay.bookingNumber} · {formatDate(stay.checkInDate)} –{' '}
        {formatDate(stay.checkOutDate)}
      </p>
      {current.isFetching && !invoice ? <Loading /> : null}
      {invoice ? (
        <dl className="details">
          <div>
            <dt>Рахунок</dt>
            <dd>{formatMoney(invoice.total)}</dd>
          </div>
          <div>
            <dt>Сплачено</dt>
            <dd>{formatMoney(invoice.paid)}</dd>
          </div>
          <div>
            <dt>{balance < 0 ? 'Переплата' : 'До сплати'}</dt>
            <dd className={balance > 0 ? 'text-danger' : undefined}>{formatMoney(Math.abs(balance))}</dd>
          </div>
        </dl>
      ) : null}
      <form className="form-stack section" onSubmit={submit}>
        <ErrorAlert error={checkOut.error} />
        {leavesEarly ? (
          <>
            <Notice>
              Достроковий виїзд: дата виїзду стане {formatDate(lastCheckOut)}, рахунок перерахується за прожиті ночі
              {lastCheckOut === today ? '' : ' (у день заїзду — за першу ніч)'}.
            </Notice>
            <label className="check">
              <input type="checkbox" name="keepUnusedNights" />
              Залишити невикористані ночі в рахунку (за правилами готелю)
            </label>
          </>
        ) : null}
        {balance > 0 ? (
          <Notice tone="warning">
            За рахунком лишилося сплатити {formatMoney(balance)}.{' '}
            {allows(user.role, 'takePayments') ? 'Прийміть оплату перед виселенням.' : null}
          </Notice>
        ) : null}
        {balance > 0 && mayConfirmDebt ? (
          <label className="check">
            <input type="checkbox" name="confirmDebt" />
            Виселити із заборгованістю (рішення менеджера готелю)
          </label>
        ) : null}
        <div className="form-actions">
          {balance > 0 && allows(user.role, 'takePayments') ? (
            <button
              type="button"
              className="btn"
              onClick={() => {
                checkOut.reset()
                setPaying(true)
              }}
            >
              Прийняти оплату
            </button>
          ) : null}
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button
            type="submit"
            className="btn btn-primary"
            disabled={checkOut.isPending}
            data-autofocus={balance <= 0 ? true : undefined}
          >
            Виселити
          </button>
        </div>
      </form>
      {paying ? (
        <PaymentDialog bookingId={stay.bookingId} kind="Payment" amount={balance} onClose={() => setPaying(false)} />
      ) : null}
    </Dialog>
  )
}
