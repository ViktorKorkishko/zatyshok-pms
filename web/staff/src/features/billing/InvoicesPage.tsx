import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { api, unwrap } from '../../api/client'
import type { InvoiceStatus } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { formatDateTime, formatMoney, invoiceStatusNames } from '../../format'
import { Empty, ErrorAlert, Field, Loading, PageHeader, Pager } from '../../ui/controls'
import { HotelSelect } from '../../ui/HotelSelect'
import { InvoiceStatusBadge, InvoiceView } from './InvoiceView'

/** Invoices of the hotel, of the network for the accountant (FR-31): by status and hotel. */
export function InvoicesPage() {
  const user = useUser()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const status = (params.get('status') ?? '') as InvoiceStatus | ''
  const hotelId = params.get('hotel') ?? ''
  const page = Number(params.get('page') ?? 1)

  const invoices = useQuery({
    queryKey: ['invoices', 'list', { status, hotelId, page }],
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/invoices', {
          params: { query: { status: status || undefined, hotelId: hotelId || undefined, page, pageSize: 25 } },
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

  return (
    <section>
      <PageHeader title="Рахунки" />
      <div className="filters">
        <Field label="Статус">
          {(props) => (
            <select {...props} value={status} onChange={(event) => update({ status: event.target.value })}>
              <option value="">Усі</option>
              {Object.entries(invoiceStatusNames).map(([value, name]) => (
                <option key={value} value={value}>
                  {name}
                </option>
              ))}
            </select>
          )}
        </Field>
        {user.hotelId ? null : (
          <Field label="Готель">
            {(props) => <HotelSelect {...props} value={hotelId} onChange={(hotel) => update({ hotel })} allLabel="Усі готелі" />}
          </Field>
        )}
      </div>
      {invoices.isPending ? <Loading /> : null}
      <ErrorAlert error={invoices.error} />
      {invoices.data && invoices.data.items.length === 0 ? <Empty>Рахунків не знайдено.</Empty> : null}
      {invoices.data && invoices.data.items.length > 0 ? (
        <>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>№</th>
                  <th>Статус</th>
                  <th>Бронювання</th>
                  <th>Платник</th>
                  <th>Відкрито</th>
                  <th className="num">Разом</th>
                  <th className="num">Сплачено</th>
                  <th className="num">Залишок</th>
                </tr>
              </thead>
              <tbody>
                {invoices.data.items.map((invoice) => (
                  <tr key={invoice.id} className="row-link" onClick={() => navigate(`/invoices/${invoice.id}`)}>
                    <td>
                      <Link to={`/invoices/${invoice.id}`} onClick={(event) => event.stopPropagation()}>
                        {invoice.number}
                      </Link>
                    </td>
                    <td>
                      <InvoiceStatusBadge status={invoice.status} />
                    </td>
                    <td>{invoice.bookingNumber}</td>
                    <td>{invoice.guestName ?? '—'}</td>
                    <td className="nowrap">{formatDateTime(invoice.openedAtUtc)}</td>
                    <td className="num">{formatMoney(invoice.total)}</td>
                    <td className="num">{formatMoney(invoice.paid)}</td>
                    <td className={invoice.balance > 0 ? 'num text-danger' : 'num'}>{formatMoney(invoice.balance)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager
            page={invoices.data.page}
            totalPages={invoices.data.totalPages}
            totalCount={invoices.data.totalCount}
            onPage={(next) => update({ page: String(next) })}
          />
        </>
      ) : null}
    </section>
  )
}

/** One invoice, for the accountant who has no access to the booking cards. */
export function InvoicePage() {
  const { id = '' } = useParams()
  const user = useUser()
  const invoice = useQuery({
    queryKey: ['invoices', id],
    queryFn: () => unwrap(api.GET('/api/v1/invoices/{id}', { params: { path: { id } } })),
  })

  if (invoice.isPending) {
    return <Loading />
  }

  if (invoice.isError) {
    return <ErrorAlert error={invoice.error} />
  }

  return (
    <section>
      <p className="muted small">
        <Link to="/invoices">← Рахунки</Link>
      </p>
      <PageHeader title={`Рахунок № ${invoice.data.number}`}>
        {allows(user.role, 'viewBookings') ? (
          <Link to={`/bookings/${invoice.data.bookingId}`} className="btn">
            Бронювання № {invoice.data.bookingNumber}
          </Link>
        ) : (
          <span className="muted">Бронювання № {invoice.data.bookingNumber}</span>
        )}
      </PageHeader>
      {invoice.data.guestName ? <p>Платник: {invoice.data.guestName}</p> : null}
      <InvoiceView invoice={invoice.data} />
    </section>
  )
}
