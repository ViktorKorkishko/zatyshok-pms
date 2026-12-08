import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import { useServices } from '../../api/lookups'
import type { Invoice, InvoiceStatus } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { formatDate, formatDateTime, formatMoney, invoiceStatusNames, paymentKindNames, paymentMethodNames, todayIso } from '../../format'
import { Badge, ErrorAlert, Field, type Tone } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'
import { PaymentDialog } from './PaymentDialog'

const statusTones: Record<InvoiceStatus, Tone> = { Open: 'warning', PartiallyPaid: 'info', Paid: 'success', Voided: 'muted' }

export function InvoiceStatusBadge({ status }: { status: InvoiceStatus }) {
  return <Badge tone={statusTones[status]}>{invoiceStatusNames[status]}</Badge>
}

/** A service line of the invoice (FR-32): a service of the catalogue, its quantity and date; the price may differ. */
function ServiceLineDialog({ invoice, onClose }: { invoice: Invoice; onClose: () => void }) {
  const refresh = useRefresh()
  const toast = useToast()
  const services = useServices()
  const [serviceId, setServiceId] = useState('')
  const service = services.data?.find((item) => item.id === serviceId)

  const add = useMutation({
    mutationFn: (body: { serviceId: string; quantity: number; unitPrice?: number; serviceDate: string }) =>
      unwrap(api.POST('/api/v1/invoices/{id}/items', { params: { path: { id: invoice.id } }, body })),
    onSuccess: async () => {
      await refresh('invoices', 'front-desk')
      toast(`Послугу «${service?.name}» додано до рахунку.`)
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const price = String(form.get('unitPrice') ?? '').trim().replace(',', '.')
    add.mutate({
      serviceId,
      quantity: Number(form.get('quantity')),
      unitPrice: price === '' ? undefined : Number(price),
      serviceDate: String(form.get('serviceDate')),
    })
  }

  const error = (name: string) => fieldError(add.error, name)
  return (
    <Dialog title="Додати послугу" onClose={onClose}>
      <form className="form-grid" onSubmit={submit}>
        <div className="field-wide">
          <ErrorAlert error={['serviceId', 'quantity', 'unitPrice', 'serviceDate'].some((n) => error(n)) ? null : add.error} />
        </div>
        <Field label="Послуга" error={error('serviceId')} wide>
          {(props) => (
            <select {...props} value={serviceId} onChange={(event) => setServiceId(event.target.value)} required>
              <option value="">Оберіть послугу</option>
              {services.data?.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name} — {formatMoney(item.price)}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Кількість" error={error('quantity')}>
          {(props) => <input {...props} name="quantity" type="number" min={1} max={100} defaultValue={1} required />}
        </Field>
        <Field label="Ціна, грн" error={error('unitPrice')} hint={service ? `За прейскурантом ${formatMoney(service.price)}` : undefined}>
          {(props) => <input {...props} name="unitPrice" inputMode="decimal" placeholder="за прейскурантом" />}
        </Field>
        <Field label="Дата" error={error('serviceDate')}>
          {(props) => <input {...props} name="serviceDate" type="date" defaultValue={todayIso()} required />}
        </Field>
        <div className="form-actions field-wide">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-primary" disabled={!serviceId || add.isPending}>
            Додати
          </button>
        </div>
      </form>
    </Dialog>
  )
}

interface VoidDialogProps {
  title: string
  confirm: string
  run: (reason: string) => Promise<unknown>
  onClose: () => void
}

/** Annulment of a payment or of the whole invoice by the accountant, always with the reason (FR-33, FR-34). */
function VoidDialog({ title, confirm, run, onClose }: VoidDialogProps) {
  const action = useMutation({ mutationFn: run, onSuccess: onClose })
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    action.mutate(String(new FormData(event.currentTarget).get('reason') ?? '').trim())
  }

  return (
    <Dialog title={title} onClose={onClose}>
      <form className="form-stack" onSubmit={submit}>
        <ErrorAlert error={fieldError(action.error, 'reason') ? null : action.error} />
        <Field label="Причина" error={fieldError(action.error, 'reason')}>
          {(props) => <textarea {...props} name="reason" maxLength={500} required />}
        </Field>
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-primary btn-danger-fill" disabled={action.isPending}>
            {confirm}
          </button>
        </div>
      </form>
    </Dialog>
  )
}

type Open = { kind: 'service' } | { kind: 'payment' } | { kind: 'refund' } | { kind: 'voidPayment'; id: string } | { kind: 'voidInvoice' }

/**
 * The invoice of a stay (FR-31 – FR-34): nights and services, payments and refunds, the balance. The reception adds
 * services and takes payments while the invoice is open; the accountant annuls a wrong payment or the invoice.
 */
export function InvoiceView({ invoice }: { invoice: Invoice }) {
  const user = useUser()
  const refresh = useRefresh()
  const toast = useToast()
  const [open, setOpen] = useState<Open | null>(null)

  const removeLine = useMutation({
    mutationFn: (itemId: string) =>
      unwrap(api.DELETE('/api/v1/invoices/{id}/items/{itemId}', { params: { path: { id: invoice.id, itemId } } })),
    onSuccess: async () => {
      await refresh('invoices', 'front-desk')
      toast('Послугу видалено з рахунку.')
    },
  })

  const voided = invoice.status === 'Voided'
  const editable = !invoice.isClosed && !voided
  const mayAddServices = editable && allows(user.role, 'addServices')
  const mayPay = !voided && allows(user.role, 'takePayments')
  const mayVoid = allows(user.role, 'voidPayments')

  async function voidPayment(id: string, reason: string) {
    await unwrap(api.POST('/api/v1/payments/{id}/void', { params: { path: { id } }, body: { reason } }))
    await refresh('invoices', 'front-desk', 'bookings')
    toast('Платіж анульовано.')
  }

  async function voidInvoice(reason: string) {
    await unwrap(api.POST('/api/v1/invoices/{id}/void', { params: { path: { id: invoice.id } }, body: { reason } }))
    await refresh('invoices', 'front-desk', 'bookings')
    toast(`Рахунок № ${invoice.number} анульовано.`)
  }

  return (
    <div className="card section">
      <div className="page-header">
        <h2>
          Рахунок № {invoice.number} <InvoiceStatusBadge status={invoice.status} />
          {invoice.isClosed && !voided ? (
            <>
              {' '}
              <Badge tone="neutral">закритий</Badge>
            </>
          ) : null}
        </h2>
        <div className="page-actions">
          {mayAddServices ? (
            <button type="button" className="btn btn-small" onClick={() => setOpen({ kind: 'service' })}>
              Додати послугу
            </button>
          ) : null}
          {mayPay && invoice.balance > 0 ? (
            <button type="button" className="btn btn-small btn-primary" onClick={() => setOpen({ kind: 'payment' })}>
              Прийняти оплату
            </button>
          ) : null}
          {mayPay && invoice.balance < 0 ? (
            <button type="button" className="btn btn-small btn-primary" onClick={() => setOpen({ kind: 'refund' })}>
              Повернути {formatMoney(-invoice.balance)}
            </button>
          ) : null}
          {mayVoid && !voided ? (
            <button type="button" className="btn btn-small btn-danger" onClick={() => setOpen({ kind: 'voidInvoice' })}>
              Анулювати рахунок
            </button>
          ) : null}
        </div>
      </div>
      <ErrorAlert error={removeLine.error} />
      <dl className="details">
        <div>
          <dt>Разом</dt>
          <dd>{formatMoney(invoice.total)}</dd>
        </div>
        <div>
          <dt>Сплачено</dt>
          <dd>{formatMoney(invoice.paid)}</dd>
        </div>
        <div>
          <dt>{invoice.balance < 0 ? 'Переплата' : 'До сплати'}</dt>
          <dd className={invoice.balance > 0 ? 'text-danger' : undefined}>{formatMoney(Math.abs(invoice.balance))}</dd>
        </div>
        {invoice.voidReason ? (
          <div>
            <dt>Причина анулювання</dt>
            <dd>{invoice.voidReason}</dd>
          </div>
        ) : null}
      </dl>

      <h3 className="section">Позиції</h3>
      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Дата</th>
              <th>Позиція</th>
              <th className="num">К-сть</th>
              <th className="num">Ціна</th>
              <th className="num">Сума</th>
              {mayAddServices ? <th aria-label="Дія" /> : null}
            </tr>
          </thead>
          <tbody>
            {invoice.items.map((item) => (
              <tr key={item.id}>
                <td className="nowrap">{formatDate(item.serviceDate)}</td>
                <td>{item.description}</td>
                <td className="num">{item.quantity}</td>
                <td className="num">{formatMoney(item.unitPrice)}</td>
                <td className="num">{formatMoney(item.amount)}</td>
                {mayAddServices ? (
                  <td className="actions-cell">
                    {item.kind === 'Service' ? (
                      <button
                        type="button"
                        className="btn btn-small btn-danger"
                        disabled={removeLine.isPending}
                        onClick={() => removeLine.mutate(item.id)}
                        aria-label={`Видалити ${item.description}`}
                      >
                        Видалити
                      </button>
                    ) : null}
                  </td>
                ) : null}
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <h3 className="section">Платежі</h3>
      {invoice.payments.length === 0 ? (
        <p className="muted">Платежів ще немає.</p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Час</th>
                <th>Вид</th>
                <th>Спосіб</th>
                <th>Примітка</th>
                <th className="num">Сума</th>
                {mayVoid ? <th aria-label="Дія" /> : null}
              </tr>
            </thead>
            <tbody>
              {invoice.payments.map((payment) => (
                <tr key={payment.id} className={payment.isVoided ? 'muted' : undefined}>
                  <td className="nowrap">{formatDateTime(payment.paidAtUtc)}</td>
                  <td>
                    {paymentKindNames[payment.kind]}
                    {payment.isVoided ? (
                      <>
                        {' '}
                        <Badge tone="muted">анульовано</Badge>
                      </>
                    ) : null}
                  </td>
                  <td>{paymentMethodNames[payment.method]}</td>
                  <td>{payment.isVoided ? payment.voidReason : (payment.note ?? '')}</td>
                  <td className="num">{formatMoney(payment.kind === 'Refund' ? -payment.amount : payment.amount)}</td>
                  {mayVoid ? (
                    <td className="actions-cell">
                      {payment.isVoided ? null : (
                        <button type="button" className="btn btn-small btn-danger" onClick={() => setOpen({ kind: 'voidPayment', id: payment.id })}>
                          Анулювати
                        </button>
                      )}
                    </td>
                  ) : null}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {open?.kind === 'service' ? <ServiceLineDialog invoice={invoice} onClose={() => setOpen(null)} /> : null}
      {open?.kind === 'payment' ? (
        <PaymentDialog bookingId={invoice.bookingId} kind="Payment" amount={invoice.balance} onClose={() => setOpen(null)} />
      ) : null}
      {open?.kind === 'refund' ? (
        <PaymentDialog bookingId={invoice.bookingId} kind="Refund" amount={-invoice.balance} onClose={() => setOpen(null)} />
      ) : null}
      {open?.kind === 'voidPayment' ? (
        <VoidDialog
          title="Анулювати платіж"
          confirm="Анулювати платіж"
          run={(reason) => voidPayment(open.id, reason)}
          onClose={() => setOpen(null)}
        />
      ) : null}
      {open?.kind === 'voidInvoice' ? (
        <VoidDialog title={`Анулювати рахунок № ${invoice.number}`} confirm="Анулювати рахунок" run={voidInvoice} onClose={() => setOpen(null)} />
      ) : null}
    </div>
  )
}
