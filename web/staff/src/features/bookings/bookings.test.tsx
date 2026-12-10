import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { Booking } from '../../api/types'
import { addDays, todayIso } from '../../format'
import { hotels, json, kyivId, mockApi, renderApp, signIn } from '../../test/api'
import { guestQuery } from '../guests/guestQuery'

const today = todayIso()

const booking = (overrides: Partial<Booking> = {}): Booking => ({
  id: 'b-9',
  number: 100009,
  status: 'New',
  hotelId: kyivId,
  hotelName: 'Затишок Київ',
  roomCategoryId: 'c-suite',
  roomCategoryName: 'Suite',
  guestId: 'g-4',
  guestName: 'Гончаренко Андрій',
  corporateClientId: null,
  corporateClientName: null,
  roomId: null,
  checkInDate: today,
  checkOutDate: addDays(today, 2),
  nightCount: 2,
  guestsCount: 1,
  source: 'Phone',
  totalPrice: 12000,
  freeCancellationUntilUtc: '2026-12-07T14:00:00Z',
  createdAtUtc: '2026-12-08T12:00:00Z',
  updatedAtUtc: null,
  guestPhone: '+380501112233',
  guestEmail: null,
  wishes: 'Пізній заїзд',
  cancellationReason: null,
  checkedInAtUtc: null,
  checkedOutAtUtc: null,
  nights: [
    { night: today, price: 6000 },
    { night: addDays(today, 1), price: 6000 },
  ],
  history: [
    { occurredAtUtc: '2026-12-08T12:00:00Z', authorUserId: 'u-2', authorName: 'Ковальчук Олена Петрівна', eventType: 'Created', fieldName: null, oldValue: null, newValue: null, comment: null },
    { occurredAtUtc: '2026-12-08T12:05:00Z', authorUserId: 'u-2', authorName: 'Ковальчук Олена Петрівна', eventType: 'FieldChanged', fieldName: 'GuestsCount', oldValue: '1', newValue: '2', comment: null },
    { occurredAtUtc: '2026-12-08T12:06:00Z', authorUserId: 'u-2', authorName: 'Ковальчук Олена Петрівна', eventType: 'FieldChanged', fieldName: 'TotalPrice', oldValue: '12000.00', newValue: '13500.00', comment: null },
    { occurredAtUtc: '2026-12-08T12:07:00Z', authorUserId: null, authorName: 'система', eventType: 'StatusChanged', fieldName: 'Status', oldValue: 'New', newValue: 'Confirmed', comment: null },
  ],
  letters: [{ type: 'BookingConfirmed', status: 'Failed', attemptCount: 5, createdAtUtc: '2026-12-08T12:07:00Z', sentAtUtc: null }],
  ...overrides,
})

const page = <T,>(items: T[]) => ({ items, page: 1, pageSize: 25, totalCount: items.length, totalPages: 1 })
const categories = page([{ id: 'c-suite', name: 'Suite', description: null, capacity: 2, isActive: true }])

describe('BookingsPage', () => {
  it('searches by the booking number when the text is a number and by the last name otherwise', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({ 'GET /api/v1/bookings': page([booking()]), 'GET /api/v1/hotels': hotels })
    renderApp('/bookings')
    await screen.findByRole('row', { name: /Гончаренко Андрій/ })

    await userEvent.type(screen.getByLabelText('№ бронювання або прізвище'), '100009{Enter}')
    await waitFor(() => expect(fake.called('GET', '/api/v1/bookings').at(-1)?.query.get('number')).toBe('100009'))
    await userEvent.clear(screen.getByLabelText('№ бронювання або прізвище'))
    await userEvent.type(screen.getByLabelText('№ бронювання або прізвище'), 'Гончаренко{Enter}')

    await waitFor(() => expect(fake.called('GET', '/api/v1/bookings').at(-1)?.query.get('guestLastName')).toBe('Гончаренко'))
    expect(fake.called('GET', '/api/v1/bookings').at(-1)?.query.get('number')).toBeNull()
  })

  it('lets a network employee choose the hotel and shows the hotel of each booking', async () => {
    signIn({ role: 'ReservationAgent', hotelId: null })
    mockApi({ 'GET /api/v1/bookings': page([booking()]), 'GET /api/v1/hotels': hotels })
    renderApp('/bookings')

    expect(await screen.findByRole('row', { name: /Затишок Київ/ })).toBeInTheDocument()
    expect(screen.getByLabelText('Готель')).toBeInTheDocument()
  })
})

describe('BookingPage', () => {
  it('shows the history in words and the letters with their delivery', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({ 'GET /api/v1/bookings/b-9': booking(), 'GET /api/v1/hotels': hotels, 'GET /api/v1/room-categories': categories })
    renderApp('/bookings/b-9')

    expect(await screen.findByRole('heading', { name: 'Бронювання № 100009' })).toBeInTheDocument()
    expect(screen.getByText('Кількість гостей: 1 → 2')).toBeInTheDocument()
    expect(screen.getByText('Вартість: 12 000,00 грн → 13 500,00 грн')).toBeInTheDocument()
    expect(screen.getByText('Статус: Нове → Підтверджене')).toBeInTheDocument()
    expect(screen.getByText(/· система/)).toBeInTheDocument()
    expect(screen.getByText('Не надіслано')).toBeInTheDocument()
    expect(screen.getByText(/спроб: 5/)).toBeInTheDocument()
  })

  it('names who made each change and filters the history by the type of the event', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({ 'GET /api/v1/bookings/b-9': booking(), 'GET /api/v1/hotels': hotels, 'GET /api/v1/room-categories': categories })
    renderApp('/bookings/b-9')

    expect(await screen.findByText('Кількість гостей: 1 → 2')).toBeInTheDocument()
    expect(screen.getAllByText(/· Ковальчук Олена Петрівна/)).toHaveLength(3)

    await userEvent.selectOptions(screen.getByLabelText('Тип події'), 'StatusChanged')
    expect(screen.getByText('Статус: Нове → Підтверджене')).toBeInTheDocument()
    expect(screen.queryByText('Кількість гостей: 1 → 2')).not.toBeInTheDocument()

    await userEvent.selectOptions(screen.getByLabelText('Тип події'), '')
    expect(screen.getByText('Кількість гостей: 1 → 2')).toBeInTheDocument()
  })

  it('confirms a new booking', async () => {
    signIn({ role: 'ReservationAgent', hotelId: null })
    const fake = mockApi({
      'GET /api/v1/bookings/b-9': booking(),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': categories,
      'POST /api/v1/bookings/b-9/confirm': () => json(200, booking({ status: 'Confirmed' })),
    })
    renderApp('/bookings/b-9')

    await userEvent.click(await screen.findByRole('button', { name: 'Підтвердити' }))

    expect(await screen.findByText('Бронювання № 100009 підтверджено.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/bookings/b-9/confirm')).toHaveLength(1)
    // The reservation department does not check guests in.
    expect(screen.queryByRole('button', { name: 'Заселити' })).not.toBeInTheDocument()
  })

  it('shows the reason of the API when the change is refused', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({
      'GET /api/v1/bookings/b-9': booking({ status: 'Confirmed' }),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': categories,
      'PUT /api/v1/bookings/b-9': () =>
        json(409, { title: 'Конфлікт', detail: 'У готелі немає вільних номерів категорії «Suite» на ніч з 08.12.2026.' }),
    })
    renderApp('/bookings/b-9')

    await userEvent.click(await screen.findByRole('button', { name: 'Змінити' }))
    const dialog = screen.getByRole('dialog', { name: 'Зміна бронювання № 100009' })
    await userEvent.click(within(dialog).getByRole('button', { name: 'Зберегти зміни' }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent('немає вільних номерів категорії «Suite»')
  })

  it('cancels a booking with the reason', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({
      'GET /api/v1/bookings/b-9': booking(),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': categories,
      'POST /api/v1/bookings/b-9/cancel': () => json(200, booking({ status: 'Cancelled', cancellationReason: 'Гість передумав' })),
    })
    renderApp('/bookings/b-9')

    await userEvent.click(await screen.findByRole('button', { name: 'Скасувати' }))
    await userEvent.type(screen.getByLabelText('Причина'), 'Гість передумав')
    await userEvent.click(screen.getByRole('button', { name: 'Скасувати бронювання' }))

    expect(await screen.findByText('Бронювання № 100009 скасовано.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/bookings/b-9/cancel')[0].body).toEqual({ reason: 'Гість передумав' })
  })
})

describe('BookingPage invoice', () => {
  it('takes a prepayment of the full price before the check-in', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({
      'GET /api/v1/bookings/b-9': booking({ status: 'Confirmed' }),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': categories,
      'GET /api/v1/invoices': page([]),
      'POST /api/v1/payments': () => json(201, {}),
    })
    renderApp('/bookings/b-9')

    await userEvent.click(await screen.findByRole('button', { name: 'Прийняти передоплату' }))
    const dialog = screen.getByRole('dialog', { name: 'Прийняти оплату' })
    expect(within(dialog).getByLabelText('Сума, грн')).toHaveValue('12000.00')
    await userEvent.clear(within(dialog).getByLabelText('Сума, грн'))
    await userEvent.type(within(dialog).getByLabelText('Сума, грн'), '6000')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Прийняти оплату' }))

    expect(await screen.findByText(/Оплату 6 000,00 грн прийнято/)).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/payments')[0].body).toEqual({ bookingId: 'b-9', kind: 'Payment', method: 'Card', amount: 6000 })
  })

  it('reloads the invoice of a prepaid booking after its dates change', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({
      'GET /api/v1/bookings/b-9': booking({ status: 'Confirmed' }),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': categories,
      'GET /api/v1/invoices': page([]),
      'PUT /api/v1/bookings/b-9': () => json(200, booking({ status: 'Confirmed', nightCount: 3 })),
    })
    renderApp('/bookings/b-9')

    await userEvent.click(await screen.findByRole('button', { name: 'Змінити' }))
    const dialog = screen.getByRole('dialog', { name: 'Зміна бронювання № 100009' })
    const invoiceRequests = fake.called('GET', '/api/v1/invoices').length
    await userEvent.click(within(dialog).getByRole('button', { name: 'Зберегти зміни' }))

    expect(await screen.findByText('Бронювання № 100009 змінено.')).toBeInTheDocument()
    expect(fake.called('GET', '/api/v1/invoices').length).toBeGreaterThan(invoiceRequests)
  })

  it('offers no prepayment to the hotel manager or after the check-in', async () => {
    signIn({ role: 'HotelManager' })
    mockApi({
      'GET /api/v1/bookings/b-9': booking({ status: 'Confirmed' }),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': categories,
      'GET /api/v1/invoices': page([]),
    })
    const { unmount } = renderApp('/bookings/b-9')
    expect(await screen.findByText(/Рахунок відкриється під час заселення/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Прийняти передоплату' })).not.toBeInTheDocument()
    unmount()

    signIn({ role: 'Receptionist' })
    mockApi({
      'GET /api/v1/bookings/b-9': booking({ status: 'CheckedIn' }),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': categories,
      'GET /api/v1/invoices': page([]),
    })
    renderApp('/bookings/b-9')
    expect(await screen.findByText(/Рахунок відкриється під час заселення/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Прийняти передоплату' })).not.toBeInTheDocument()
  })
})

describe('NewBookingPage', () => {
  it('books a free category for a found guest in three steps', async () => {
    signIn({ role: 'Receptionist' })
    const guest = {
      id: 'g-1', lastName: 'Коваленко', firstName: 'Олена', middleName: null, fullName: 'Коваленко Олена', birthDate: null,
      citizenship: null, documentType: 'Passport', documentNumber: 'МК123456', phone: '+380501112233', email: null,
      preferences: null, staffNotes: null, hasAccount: false, hasDocument: true, anonymizedAtUtc: null,
      createdAtUtc: '2026-12-08T10:00:00Z', updatedAtUtc: null,
    }
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/availability': {
        checkIn: today, checkOut: addDays(today, 1), nightCount: 1, guests: 1,
        hotels: [{
          hotelId: kyivId, name: 'Затишок Київ', city: 'Київ', address: 'вул. Хрещатик, 1',
          categories: [{ roomCategoryId: 'c-standard', name: 'Standard', description: null, capacity: 2, amenities: ['Wi-Fi'], availableRooms: 2, totalPrice: 2500, nights: [] }],
        }],
      },
      'GET /api/v1/guests': page([guest]),
      'POST /api/v1/bookings': () => json(201, booking({ id: 'b-10', number: 100010, status: 'Confirmed' })),
      'GET /api/v1/bookings/b-10': booking({ id: 'b-10', number: 100010, status: 'Confirmed' }),
      'GET /api/v1/room-categories': categories,
    })
    renderApp('/bookings/new')

    await userEvent.click(await screen.findByRole('button', { name: 'Знайти номери' }))
    await userEvent.click(await screen.findByRole('button', { name: 'Обрати' }))
    await userEvent.type(screen.getByLabelText('Прізвище, телефон або пошта'), 'Коваленко{Enter}')
    await userEvent.click(await screen.findByRole('button', { name: /Коваленко Олена/ }))
    await userEvent.click(screen.getByRole('button', { name: 'Створити бронювання на 2 500,00 грн' }))

    expect(await screen.findByText('Бронювання № 100010 створено.')).toBeInTheDocument()
    expect(fake.called('GET', '/api/v1/availability')[0].query.get('hotelId')).toBe(kyivId)
    expect(fake.called('POST', '/api/v1/bookings')[0].body).toEqual({
      hotelId: kyivId,
      roomCategoryId: 'c-standard',
      guestId: 'g-1',
      checkIn: today,
      checkOut: addDays(today, 1),
      guestsCount: 1,
      source: 'WalkIn',
      wishes: null,
      confirmedByGuest: true,
    })
  })
})

describe('guestQuery', () => {
  it('reads a phone, an e-mail or a last name from one search field', () => {
    expect(guestQuery('+380 (50) 111-22-33')).toEqual({ phone: '+380501112233' })
    expect(guestQuery('olena@example.com')).toEqual({ email: 'olena@example.com' })
    expect(guestQuery(' Коваленко ')).toEqual({ lastName: 'Коваленко' })
    expect(guestQuery('')).toEqual({})
  })
})
