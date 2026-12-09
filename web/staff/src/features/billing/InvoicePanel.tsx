import { useQuery } from '@tanstack/react-query'
import { api, unwrap } from '../../api/client'
import { ErrorAlert, Loading } from '../../ui/controls'
import { InvoiceView } from './InvoiceView'

/** The invoice of a booking in its card; a booking without a prepayment or a check-in has none yet. */
export function InvoicePanel({ bookingId }: { bookingId: string }) {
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
    return <p className="muted section">Рахунок відкриється під час заселення або з першою передоплатою.</p>
  }

  return <InvoiceView invoice={invoice} />
}
