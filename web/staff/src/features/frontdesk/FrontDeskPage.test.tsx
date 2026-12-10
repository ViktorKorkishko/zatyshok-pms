import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { Stay } from '../../api/types'
import { hotels, json, kyivId, mockApi, renderApp, signIn } from '../../test/api'

const stay = (overrides: Partial<Stay>): Stay => ({
  bookingId: 'b-1',
  bookingNumber: 100006,
  status: 'Confirmed',
  hotelId: kyivId,
  guestId: 'g-1',
  guestName: 'Коваленко Олена',
  guestHasDocument: true,
  roomCategoryId: 'c-standard',
  roomCategoryName: 'Standard',
  roomId: null,
  roomNumber: null,
  checkInDate: '2026-12-08',
  checkOutDate: '2026-12-10',
  guestsCount: 1,
  totalPrice: 5000,
  invoice: null,
  hasReadyRoom: null,
  ...overrides,
})

const inHouse = stay({
  bookingId: 'b-2',
  bookingNumber: 100008,
  status: 'CheckedIn',
  guestName: 'Сидоренко Марія',
  roomId: 'r-202',
  roomNumber: '202',
  checkInDate: '2026-12-07',
  checkOutDate: '2026-12-08',
  invoice: { id: 'i-2', status: 'Open', total: 3500, paid: 0, balance: 3500, isClosed: false },
})

const dashboard = (overrides = {}) => ({
  hotelId: kyivId,
  hotelName: 'Затишок Київ',
  today: '2026-12-08',
  arrivals: [stay({})],
  departures: [inHouse],
  inHouse: [inHouse],
  roomsByStatus: { Free: 3, Reserved: 0, Occupied: 1, Dirty: 1, OutOfOrder: 0 },
  ...overrides,
})

const roomOption = (id: string, number: string, overrides = {}) => ({
  id,
  number,
  floor: 1,
  roomCategoryId: 'c-standard',
  roomCategoryName: 'Standard',
  status: 'Free',
  isBookedCategory: true,
  isReservedForThisBooking: false,
  ...overrides,
})

describe('FrontDeskPage', () => {
  it('shows the day of the hotel: rooms by status, arrivals, departures and guests in house', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({ 'GET /api/v1/front-desk/dashboard': dashboard(), 'GET /api/v1/hotels': hotels })
    renderApp('/front-desk')

    expect(await screen.findByRole('heading', { name: 'Рецепція · 08.12.2026' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /Вільний\s*3/ })).toHaveAttribute('href', '/rooms?status=Free')
    expect(screen.getByRole('heading', { name: 'Заїзди · 1' })).toBeInTheDocument()
    expect(screen.getByRole('row', { name: /Коваленко Олена/ })).toBeInTheDocument()
    expect(screen.getAllByRole('row', { name: /Сидоренко Марія.*3 500,00 грн/ })).toHaveLength(2)
  })

  it('marks whether a clean room of the category waits for each arrival without a room', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({
      'GET /api/v1/front-desk/dashboard': dashboard({
        arrivals: [
          stay({ hasReadyRoom: true }),
          stay({ bookingId: 'b-3', bookingNumber: 100010, guestName: 'Петренко Іван', hasReadyRoom: false }),
          stay({ bookingId: 'b-4', bookingNumber: 100011, guestName: 'Бондар Ольга', roomId: 'r-105', roomNumber: '105', hasReadyRoom: true }),
        ],
      }),
      'GET /api/v1/hotels': hotels,
    })
    renderApp('/front-desk')

    expect(within(await screen.findByRole('row', { name: /Коваленко/ })).getByText('номер готовий')).toBeInTheDocument()
    expect(within(screen.getByRole('row', { name: /Петренко/ })).getByText('готового номера немає')).toBeInTheDocument()
    const assigned = screen.getByRole('row', { name: /Бондар/ })
    expect(within(assigned).getByText('105')).toBeInTheDocument()
    expect(within(assigned).queryByText('номер готовий')).not.toBeInTheDocument()
  })

  it('checks a guest in with the suggested room in two actions', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({
      'GET /api/v1/front-desk/dashboard': dashboard(),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/front-desk/bookings/b-1/rooms': [
        roomOption('r-201', '201', { status: 'Dirty' }),
        roomOption('r-101', '101'),
        roomOption('r-301', '301', { roomCategoryName: 'Suite', isBookedCategory: false }),
      ],
      'POST /api/v1/front-desk/bookings/b-1/check-in': () =>
        json(200, stay({ status: 'CheckedIn', roomId: 'r-101', roomNumber: '101' })),
    })
    renderApp('/front-desk')

    await userEvent.click(within(await screen.findByRole('row', { name: /Коваленко/ })).getByRole('button', { name: 'Заселити' }))
    const submit = await screen.findByRole('button', { name: 'Заселити у 101' })
    await waitFor(() => expect(submit).toHaveFocus())
    expect(screen.getByRole('radio', { name: /201/ })).toBeDisabled()
    await userEvent.keyboard('{Enter}')

    expect(await screen.findByText('Коваленко Олена: заселено в номер 101.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/front-desk/bookings/b-1/check-in')[0].body).toEqual({ roomId: 'r-101' })
  })

  it('asks for the document of a guest who has none before the check-in', async () => {
    signIn({ role: 'Receptionist' })
    const guest = {
      id: 'g-1', lastName: 'Коваленко', firstName: 'Олена', middleName: null, fullName: 'Коваленко Олена',
      birthDate: null, citizenship: null, documentType: null, documentNumber: null, phone: '+380501112233',
      email: null, preferences: null, staffNotes: null, hasAccount: false, hasDocument: false,
      anonymizedAtUtc: null, createdAtUtc: '2026-12-08T10:00:00Z', updatedAtUtc: null,
    }
    const fake = mockApi({
      'GET /api/v1/front-desk/dashboard': dashboard({ arrivals: [stay({ guestHasDocument: false })] }),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/front-desk/bookings/b-1/rooms': [roomOption('r-101', '101')],
      'GET /api/v1/guests/g-1': guest,
      'PUT /api/v1/guests/g-1': () => json(200, { ...guest, documentType: 'Passport', documentNumber: 'МК123456', hasDocument: true }),
    })
    renderApp('/front-desk')

    await userEvent.click(within(await screen.findByRole('row', { name: /Коваленко/ })).getByRole('button', { name: 'Заселити' }))
    expect(await screen.findByRole('button', { name: 'Заселити у 101' })).toBeDisabled()
    await userEvent.type(await screen.findByLabelText('Серія і номер'), 'МК123456')
    await userEvent.click(screen.getByRole('button', { name: 'Зберегти документ' }))

    await waitFor(() => expect(screen.getByRole('button', { name: 'Заселити у 101' })).toBeEnabled())
    expect(fake.called('PUT', '/api/v1/guests/g-1')[0].body).toMatchObject({
      lastName: 'Коваленко',
      phone: '+380501112233',
      documentType: 'Passport',
      documentNumber: 'МК123456',
    })
  })

  it('lets the receptionist take the payment before the check-out', async () => {
    signIn({ role: 'Receptionist' })
    let paid = false
    const fake = mockApi({
      'GET /api/v1/front-desk/dashboard': dashboard(),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/front-desk/bookings/b-2': () =>
        json(200, paid ? { ...inHouse, invoice: { ...inHouse.invoice!, paid: 3500, balance: 0, status: 'Paid' } } : inHouse),
      'POST /api/v1/payments': () => {
        paid = true
        return json(201, {})
      },
      'POST /api/v1/front-desk/bookings/b-2/check-out': () =>
        json(200, { ...inHouse, status: 'Completed', invoice: { ...inHouse.invoice!, paid: 3500, balance: 0, isClosed: true } }),
    })
    renderApp('/front-desk')

    const rows = await screen.findAllByRole('row', { name: /Сидоренко/ })
    await userEvent.click(within(rows[0]).getByRole('button', { name: 'Виселити' }))
    expect(await screen.findByText(/лишилося сплатити 3 500,00 грн/)).toBeInTheDocument()
    expect(screen.queryByLabelText(/із заборгованістю/)).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Прийняти оплату' }))
    await userEvent.click(within(screen.getByRole('dialog', { name: 'Прийняти оплату' })).getByRole('button', { name: 'Прийняти оплату' }))
    await waitFor(() => expect(screen.queryByText(/лишилося сплатити/)).not.toBeInTheDocument())
    await userEvent.click(within(screen.getByRole('dialog', { name: /Виселення/ })).getByRole('button', { name: 'Виселити' }))

    expect(await screen.findByText('Сидоренко Марія виселено, номер 202 чекає прибирання.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/payments')[0].body).toEqual({
      bookingId: 'b-2',
      kind: 'Payment',
      method: 'Card',
      amount: 3500,
    })
    expect(fake.called('POST', '/api/v1/front-desk/bookings/b-2/check-out')[0].body).toEqual({
      confirmDebt: false,
      keepUnusedNights: false,
    })
  })

  it('lets only the hotel manager check a guest out with a debt', async () => {
    signIn({ role: 'HotelManager' })
    const fake = mockApi({
      'GET /api/v1/front-desk/dashboard': dashboard(),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/front-desk/bookings/b-2': inHouse,
      'POST /api/v1/front-desk/bookings/b-2/check-out': () => json(200, { ...inHouse, status: 'Completed' }),
    })
    renderApp('/front-desk')

    // The manager checks out but does not check in.
    expect(await screen.findByRole('row', { name: /Коваленко/ })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Заселити' })).not.toBeInTheDocument()
    await userEvent.click(within(screen.getAllByRole('row', { name: /Сидоренко/ })[0]).getByRole('button', { name: 'Виселити' }))
    expect(screen.queryByRole('button', { name: 'Прийняти оплату' })).not.toBeInTheDocument()
    await userEvent.click(await screen.findByLabelText(/Виселити із заборгованістю/))
    await userEvent.click(within(screen.getByRole('dialog', { name: /Виселення/ })).getByRole('button', { name: 'Виселити' }))

    await screen.findByText(/виселено/)
    expect(fake.called('POST', '/api/v1/front-desk/bookings/b-2/check-out')[0].body).toEqual({
      confirmDebt: true,
      keepUnusedNights: false,
    })
  })

  it('offers to keep the unused nights when a guest leaves early', async () => {
    signIn({ role: 'Receptionist' })
    const early = { ...inHouse, checkInDate: '2026-12-06', checkOutDate: '2026-12-10', invoice: { ...inHouse.invoice!, paid: 3500, balance: 0 } }
    mockApi({
      'GET /api/v1/front-desk/dashboard': dashboard({ departures: [], inHouse: [early] }),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/front-desk/bookings/b-2': early,
    })
    renderApp('/front-desk')

    await userEvent.click(within(await screen.findByRole('row', { name: /Сидоренко/ })).getByRole('button', { name: 'Виселити' }))

    expect(await screen.findByText(/Достроковий виїзд/)).toBeInTheDocument()
    expect(screen.getByLabelText(/Залишити невикористані ночі/)).not.toBeChecked()
  })

  it('counts a departure on the arrival day as early, with the first night paid', async () => {
    signIn({ role: 'Receptionist' })
    const arrivedToday = { ...inHouse, checkInDate: '2026-12-08', checkOutDate: '2026-12-10', invoice: { ...inHouse.invoice!, paid: 5000, balance: 0 } }
    mockApi({
      'GET /api/v1/front-desk/dashboard': dashboard({ departures: [], inHouse: [arrivedToday] }),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/front-desk/bookings/b-2': arrivedToday,
    })
    renderApp('/front-desk')

    await userEvent.click(within(await screen.findByRole('row', { name: /Сидоренко/ })).getByRole('button', { name: 'Виселити' }))

    expect(await screen.findByText(/дата виїзду стане 09\.12\.2026.*за першу ніч/)).toBeInTheDocument()
    expect(screen.getByLabelText(/Залишити невикористані ночі/)).not.toBeChecked()
  })

  it('finds a guest by the booking number from the keyboard', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({ 'GET /api/v1/front-desk/dashboard': dashboard(), 'GET /api/v1/hotels': hotels })
    renderApp('/front-desk')
    await screen.findByRole('row', { name: /Коваленко/ })

    await userEvent.keyboard('/')
    expect(screen.getByLabelText('Пошук гостя')).toHaveFocus()
    await userEvent.keyboard('100008')

    expect(screen.queryByRole('row', { name: /Коваленко/ })).not.toBeInTheDocument()
    expect(screen.getAllByRole('row', { name: /Сидоренко/ })).toHaveLength(2)
  })

  it('hurries the cleaning of a dirty room of the booked category while the guest waits', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({
      'GET /api/v1/front-desk/dashboard': dashboard({ arrivals: [stay({ hasReadyRoom: false })] }),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/front-desk/bookings/b-1/rooms': [roomOption('r-201', '201', { status: 'Dirty' })],
      'POST /api/v1/housekeeping-tasks/urgent': () => json(200, []),
    })
    renderApp('/front-desk')

    await userEvent.click(within(await screen.findByRole('row', { name: /Коваленко/ })).getByRole('button', { name: 'Заселити' }))
    await userEvent.click(await screen.findByRole('button', { name: 'Прибрати першочергово' }))

    expect(await screen.findByText('Прибирання номера 201 стало терміновим: покоївка побачить його першим.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/housekeeping-tasks/urgent')[0].body).toEqual({ roomId: 'r-201' })
    expect(screen.getByRole('button', { name: 'Прибирання термінове' })).toBeDisabled()
    expect(screen.getByRole('radio', { name: /201/ })).toBeDisabled()
  })

  it('shows why the cleaning cannot be hurried when the room has no open task', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({
      'GET /api/v1/front-desk/dashboard': dashboard(),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/front-desk/bookings/b-1/rooms': [roomOption('r-201', '201', { status: 'Dirty' }), roomOption('r-101', '101')],
      'POST /api/v1/housekeeping-tasks/urgent': () =>
        json(409, { title: 'Конфлікт', detail: 'Для номера 201 немає відкритого завдання на прибирання.' }),
    })
    renderApp('/front-desk')

    await userEvent.click(within(await screen.findByRole('row', { name: /Коваленко/ })).getByRole('button', { name: 'Заселити' }))
    await userEvent.click(await screen.findByRole('button', { name: 'Прибрати першочергово' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Для номера 201 немає відкритого завдання на прибирання.')
    expect(screen.getByRole('button', { name: 'Прибрати першочергово' })).toBeEnabled()
  })
})
