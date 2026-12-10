import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, unwrap } from '../../api/client'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { ErrorAlert, Loading } from '../../ui/controls'
import { InvoiceView } from './InvoiceView'
import { PaymentDialog } from './PaymentDialog'

/**
 * The invoice of a booking in its card; a booking without a prepayment or a check-in has none yet. Before the
 * check-in the front desk takes a prepayment here, and the first one opens the invoice (FR-31, FR-33).
 * @param prepayment The amount to offer for a prepayment: the price of a booking that is not checked in yet.
 */
export function InvoicePanel({ bookingId, prepayment }: { bookingId: string; prepayment?: number }) {
  const user = useUser()
  const [paying, setPaying] = useState(false)
  const invoices = useQuery({
    queryKey: ['invoices', 'booking', bookingId],
    queryFn: () => unwrap(api.GET('/api/v1/invoices', { params: { query: { bookingId, pageSize: 5 } } })),
  })

  if (invoices.isPending) {
    return <Loading />
  }

  if (invoices.isError) {
    return <ErrorAlert error={invoices.error} />
  }

  const invoice = invoices.data.items.find((item) => item.status !== 'Voided') ?? invoices.data.items[0]
  if (!invoice) {
    const mayPrepay = prepayment !== undefined && allows(user.role, 'takePayments') && allows(user.role, 'checkIn')
    return (
      <div className="section">
        <p className="muted">Рахунок відкриється під час заселення або з першою передоплатою.</p>
        {mayPrepay ? (
          <button type="button" className="btn" onClick={() => setPaying(true)}>
            Прийняти передоплату
          </button>
        ) : null}
        {paying ? <PaymentDialog bookingId={bookingId} kind="Payment" amount={prepayment ?? 0} onClose={() => setPaying(false)} /> : null}
      </div>
    )
  }

  return <InvoiceView invoice={invoice} />
}
