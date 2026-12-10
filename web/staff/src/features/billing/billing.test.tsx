import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { Invoice } from '../../api/types'
import { hotels, json, kyivId, mockApi, renderApp, signIn } from '../../test/api'

const invoice = (overrides: Partial<Invoice> = {}): Invoice => ({
  id: 'i-1',
  number: 100004,
  bookingId: 'b-1',
  bookingNumber: 100006,
  hotelId: kyivId,
  guestName: 'Коваленко Олена',
  corporateClientId: null,
  status: 'PartiallyPaid',
  total: 5200,
  paid: 2500,
  balance: 2700,
  openedAtUtc: '2026-12-08T12:02:00Z',
  isClosed: false,
  closedAtUtc: null,
  voidedAtUtc: null,
  voidedByUserId: null,
  voidReason: null,
  items: [
    { id: 'line-1', kind: 'Accommodation', serviceId: null, description: 'Проживання', serviceDate: '2026-12-08', quantity: 1, unitPrice: 2500, amount: 2500, createdByUserId: null, createdAtUtc: '2026-12-08T12:02:00Z' },
    { id: 'line-2', kind: 'Accommodation', serviceId: null, description: 'Проживання', serviceDate: '2026-12-09', quantity: 1, unitPrice: 2500, amount: 2500, createdByUserId: null, createdAtUtc: '2026-12-08T12:02:00Z' },
    { id: 'line-3', kind: 'Service', serviceId: 's-1', description: 'Паркування', serviceDate: '2026-12-08', quantity: 1, unitPrice: 200, amount: 200, createdByUserId: 'u-2', createdAtUtc: '2026-12-08T13:00:00Z' },
  ],
  payments: [
    { id: 'p-1', kind: 'Payment', method: 'Card', amount: 2500, paidAtUtc: '2026-12-08T12:10:00Z', note: null, createdByUserId: 'u-2', createdAtUtc: '2026-12-08T12:10:00Z', isVoided: false, voidedAtUtc: null, voidedByUserId: null, voidReason: null },
  ],
  ...overrides,
})

const list = (items: Invoice[]) => ({ items, page: 1, pageSize: 25, totalCount: items.length, totalPages: 1 })
const services = list([]) as unknown as Record<string, unknown>

describe('InvoiceView', () => {
  it('lets the accountant annul a payment with the reason, but not change the lines', async () => {
    signIn({ role: 'Accountant', hotelId: null })
    const fake = mockApi({
      'GET /api/v1/invoices/i-1': invoice(),
      'GET /api/v1/hotels': hotels,
      'POST /api/v1/payments/p-1/void': () => json(200, invoice({ paid: 0, balance: 5200 })),
    })
    renderApp('/invoices/i-1')

    const payment = await screen.findByRole('row', { name: /Оплата.*Картка/ })
    expect(screen.queryByRole('button', { name: 'Додати послугу' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Видалити/ })).not.toBeInTheDocument()
    await userEvent.click(within(payment).getByRole('button', { name: 'Анулювати' }))
    await userEvent.type(screen.getByLabelText('Причина'), 'Помилкова сума')
    await userEvent.click(screen.getByRole('button', { name: 'Анулювати платіж' }))

    expect(await screen.findByText('Платіж анульовано.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/payments/p-1/void')[0].body).toEqual({ reason: 'Помилкова сума' })
    // The accountant has no booking cards: the number is plain text.
    expect(screen.queryByRole('link', { name: /Бронювання № 100006/ })).not.toBeInTheDocument()
  })

  it('lets the reception add a service and remove a wrong one while the invoice is open', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({
      'GET /api/v1/invoices/i-1': invoice(),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/services': {
        ...services,
        items: [{ id: 's-2', name: 'Сніданок', description: null, price: 350, isActive: true }],
      },
      'POST /api/v1/invoices/i-1/items': () => json(201, invoice()),
      'DELETE /api/v1/invoices/i-1/items/line-3': () => json(204),
    })
    renderApp('/invoices/i-1')

    await userEvent.click(await screen.findByRole('button', { name: 'Видалити Паркування' }))
    expect(await screen.findByText('Послугу видалено з рахунку.')).toBeInTheDocument()
    // Nights of the stay are not removed by hand.
    expect(screen.getAllByRole('button', { name: /Видалити/ })).toHaveLength(1)

    await userEvent.click(screen.getByRole('button', { name: 'Додати послугу' }))
    await userEvent.selectOptions(await screen.findByLabelText('Послуга'), 's-2')
    await userEvent.clear(screen.getByLabelText('Кількість'))
    await userEvent.type(screen.getByLabelText('Кількість'), '2')
    await userEvent.click(screen.getByRole('button', { name: 'Додати' }))

    expect(await screen.findByText('Послугу «Сніданок» додано до рахунку.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/invoices/i-1/items')[0].body).toMatchObject({ serviceId: 's-2', quantity: 2 })
  })

  it('offers a refund of an overpayment after an early departure', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({
      'GET /api/v1/invoices/i-1': invoice({ isClosed: true, status: 'Paid', total: 2500, paid: 5000, balance: -2500 }),
      'GET /api/v1/hotels': hotels,
      'POST /api/v1/payments': () => json(201, invoice()),
    })
    renderApp('/invoices/i-1')

    await userEvent.click(await screen.findByRole('button', { name: 'Повернути 2 500,00 грн' }))
    expect(screen.queryByRole('button', { name: 'Додати послугу' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Записати повернення' }))

    expect(await screen.findByText('Повернення 2 500,00 грн записано.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/payments')[0].body).toEqual({ bookingId: 'b-1', kind: 'Refund', method: 'Card', amount: 2500 })
  })
})
