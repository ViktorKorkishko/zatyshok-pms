import { useMutation } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import type { PaymentKind, PaymentMethod } from '../../api/types'
import { formatMoney, paymentMethodNames } from '../../format'
import { ErrorAlert, Field } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'

interface PaymentDialogProps {
  bookingId: string
  kind: PaymentKind
  /** The amount to offer: the balance for a payment, the overpayment for a refund. */
  amount: number
  onClose: () => void
}

/** A payment or a refund for the invoice of a booking (FR-33): cash, card or bank transfer. */
export function PaymentDialog({ bookingId, kind, amount, onClose }: PaymentDialogProps) {
  const refresh = useRefresh()
  const toast = useToast()
  const pay = useMutation({
    mutationFn: (body: { method: PaymentMethod; amount: number; note?: string }) =>
      unwrap(api.POST('/api/v1/payments', { body: { bookingId, kind, ...body } })),
    onSuccess: async (_invoice, body) => {
      await refresh('invoices', 'front-desk', 'bookings')
      toast(kind === 'Refund' ? `Повернення ${formatMoney(body.amount)} записано.` : `Оплату ${formatMoney(body.amount)} прийнято.`)
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const note = String(form.get('note') ?? '').trim()
    pay.mutate({
      method: form.get('method') as PaymentMethod,
      amount: Number(String(form.get('amount')).replace(',', '.')),
      note: note || undefined,
    })
  }

  return (
    <Dialog title={kind === 'Refund' ? 'Повернення коштів' : 'Прийняти оплату'} onClose={onClose}>
      <form className="form-stack" onSubmit={submit}>
        <ErrorAlert error={fieldError(pay.error, 'amount') ? null : pay.error} />
        <Field label="Спосіб">
          {(props) => (
            <select {...props} name="method" defaultValue="Card">
              {Object.entries(paymentMethodNames).map(([value, name]) => (
                <option key={value} value={value}>
                  {name}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Сума, грн" error={fieldError(pay.error, 'amount')}>
          {(props) => (
            <input {...props} name="amount" inputMode="decimal" defaultValue={amount.toFixed(2)} required data-autofocus />
          )}
        </Field>
        <Field label="Примітка">{(props) => <input {...props} name="note" maxLength={500} />}</Field>
        <div className="form-actions">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-primary" disabled={pay.isPending}>
            {kind === 'Refund' ? 'Записати повернення' : 'Прийняти оплату'}
          </button>
        </div>
      </form>
    </Dialog>
  )
}
