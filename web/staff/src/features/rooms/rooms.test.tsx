import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { Room } from '../../api/types'
import { hotels, json, kyivId, mockApi, renderApp, signIn } from '../../test/api'

const page = <T,>(items: T[]) => ({ items, page: 1, pageSize: 100, totalCount: items.length, totalPages: 1 })

const room = (number: string, overrides: Partial<Room> = {}): Room => ({
  id: `r-${number}`,
  hotelId: kyivId,
  number,
  floor: Number(number[0]),
  roomCategoryId: 'c-std',
  roomCategoryName: 'Standard',
  capacity: 2,
  amenities: null,
  notes: null,
  status: 'Free',
  isActive: true,
  ...overrides,
})

const rooms = [room('101', { status: 'Occupied' }), room('102'), room('201', { status: 'Dirty' }), room('202', { status: 'Dirty' })]

describe('RoomsPage', () => {
  it('opens filtered by the state from the front desk and groups the rooms by floor', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({ 'GET /api/v1/hotels': hotels, 'GET /api/v1/room-categories': page([]), 'GET /api/v1/rooms': page(rooms) })
    renderApp('/rooms?status=Dirty')

    expect(await screen.findByRole('button', { name: /^201/ })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /^202/ })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^101/ })).not.toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Поверх 2' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Потребує прибирання · 2' })).toHaveAttribute('aria-pressed', 'true')

    await userEvent.click(screen.getByRole('button', { name: 'Усі · 4' }))
    expect(screen.getByRole('button', { name: /^101/ })).toBeInTheDocument()
  })

  it('takes a free room out of service with the description of the fault', async () => {
    signIn({ role: 'HotelManager' })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': page([]),
      'GET /api/v1/rooms': page(rooms),
      'GET /api/v1/rooms/r-102': room('102'),
      'POST /api/v1/maintenance-issues': () =>
        json(201, { id: 'm-1', roomId: 'r-102', roomNumber: '102', description: 'Не працює сейф.', isOpen: true }),
    })
    renderApp('/rooms')

    await userEvent.click(await screen.findByRole('button', { name: /^102/ }))
    const card = screen.getByRole('dialog', { name: 'Номер 102' })
    await userEvent.click(within(card).getByRole('button', { name: 'Повідомити про несправність' }))
    const report = screen.getByRole('dialog', { name: 'Несправність у номері 102' })
    await userEvent.type(within(report).getByLabelText('Що несправно'), 'Не працює сейф.')
    await userEvent.click(within(report).getByRole('button', { name: 'Вивести на ремонт' }))

    expect(await screen.findByText('Номер 102 виведено на ремонт.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/maintenance-issues')[0].body).toEqual({
      roomId: 'r-102',
      description: 'Не працює сейф.',
      housekeepingTaskId: null,
    })
  })

  it('does not take an occupied room out of service but keeps the note', async () => {
    signIn({ role: 'HeadHousekeeper' })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': page([]),
      'GET /api/v1/rooms': page(rooms),
      'GET /api/v1/rooms/r-101': room('101', { status: 'Occupied' }),
      'POST /api/v1/rooms/r-101/notes': () => json(200, room('101', { status: 'Occupied', notes: 'Не охолоджує кондиціонер.' })),
    })
    renderApp('/rooms')

    await userEvent.click(await screen.findByRole('button', { name: /^101/ }))
    const card = screen.getByRole('dialog', { name: 'Номер 101' })
    expect(within(card).queryByRole('button', { name: 'Повідомити про несправність' })).not.toBeInTheDocument()
    expect(within(card).getByText(/У номері живе гість/)).toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'Деактивувати номер' })).not.toBeInTheDocument()
    await userEvent.type(within(card).getByLabelText('Нова примітка'), 'Не охолоджує кондиціонер.')
    await userEvent.click(within(card).getByRole('button', { name: 'Додати примітку' }))

    expect(await screen.findByText('Примітку до номера 101 додано.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/rooms/r-101/notes')[0].body).toEqual({ note: 'Не охолоджує кондиціонер.' })
  })

  it('lets the administrator of the network pick the hotel and deactivate a room after a confirmation', async () => {
    signIn({ role: 'Administrator', hotelId: null })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': page([]),
      'GET /api/v1/rooms': page([room('102')]),
      'GET /api/v1/rooms/r-102': room('102'),
      'POST /api/v1/rooms/r-102/deactivate': () => json(200, room('102', { isActive: false })),
    })
    renderApp('/rooms')

    await userEvent.click(await screen.findByRole('button', { name: /^102/ }))
    expect(fake.called('GET', '/api/v1/rooms')[0].query.get('hotelId')).toBe(kyivId)
    const card = screen.getByRole('dialog', { name: 'Номер 102' })
    expect(within(card).queryByLabelText('Нова примітка')).not.toBeInTheDocument()
    await userEvent.click(within(card).getByRole('button', { name: 'Деактивувати номер' }))
    await userEvent.click(within(card).getByRole('button', { name: 'Так, деактивувати' }))

    expect(await screen.findByText('Номер 102 деактивовано.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/rooms/r-102/deactivate')).toHaveLength(1)
  })

  it('adds a room to the hotel of the manager and shows it on the floor', async () => {
    signIn({ role: 'HotelManager' })
    const categories = page([{ id: 'c-std', name: 'Standard', description: null, capacity: 2, isActive: true }])
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': categories,
      'GET /api/v1/rooms': page(rooms),
      'POST /api/v1/rooms': () => json(201, room('305', { floor: 3, amenities: 'кондиціонер, сейф' })),
    })
    renderApp('/rooms')

    await userEvent.click(await screen.findByRole('button', { name: 'Додати номер' }))
    const form = screen.getByRole('dialog', { name: 'Новий номер' })
    await userEvent.type(within(form).getByLabelText('Номер на дверях'), '305')
    await userEvent.type(within(form).getByLabelText('Поверх'), '3')
    await userEvent.selectOptions(within(form).getByLabelText('Категорія'), 'c-std')
    await userEvent.type(within(form).getByLabelText('Зручності'), 'кондиціонер, сейф')
    await userEvent.click(within(form).getByRole('button', { name: 'Додати номер' }))

    expect(await screen.findByText('Номер 305 додано.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/rooms')[0].body).toEqual({
      hotelId: kyivId,
      number: '305',
      floor: 3,
      roomCategoryId: 'c-std',
      capacity: null,
      amenities: 'кондиціонер, сейф',
      notes: null,
    })
  })

  it('changes the characteristics of a room and shows the field the API refused', async () => {
    signIn({ role: 'HotelManager' })
    let attempt = 0
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': page([{ id: 'c-std', name: 'Standard', description: null, capacity: 2, isActive: true }]),
      'GET /api/v1/rooms': page(rooms),
      'GET /api/v1/rooms/r-102': room('102'),
      'PUT /api/v1/rooms/r-102': () =>
        ++attempt === 1
          ? json(400, { title: 'Некоректні дані', errors: { Capacity: ['Місткість номера не може бути меншою за місткість категорії (2).'] } })
          : json(200, room('102', { capacity: 3 })),
    })
    renderApp('/rooms')

    await userEvent.click(await screen.findByRole('button', { name: /^102/ }))
    await userEvent.click(within(screen.getByRole('dialog', { name: 'Номер 102' })).getByRole('button', { name: 'Змінити характеристики' }))
    const form = screen.getByRole('dialog', { name: 'Номер 102: характеристики' })
    expect(within(form).getByLabelText('Номер на дверях')).toHaveValue('102')
    await userEvent.clear(within(form).getByLabelText('Місткість'))
    await userEvent.type(within(form).getByLabelText('Місткість'), '1')
    await userEvent.click(within(form).getByRole('button', { name: 'Зберегти' }))
    expect(await within(form).findByText(/не може бути меншою за місткість категорії/)).toBeInTheDocument()

    await userEvent.clear(within(form).getByLabelText('Місткість'))
    await userEvent.type(within(form).getByLabelText('Місткість'), '3')
    await userEvent.click(within(form).getByRole('button', { name: 'Зберегти' }))

    expect(await screen.findByText('Номер 102 збережено.')).toBeInTheDocument()
    expect(fake.called('PUT', '/api/v1/rooms/r-102')[1].body).toMatchObject({ number: '102', floor: 1, capacity: 3 })
  })

  it('deletes a room after a confirmation and explains when a room with history can only be deactivated', async () => {
    signIn({ role: 'Administrator', hotelId: null })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': page([]),
      'GET /api/v1/rooms': page([room('101'), room('102')]),
      'GET /api/v1/rooms/r-101': room('101'),
      'GET /api/v1/rooms/r-102': room('102'),
      'DELETE /api/v1/rooms/r-101': () =>
        json(409, { title: 'Конфлікт', detail: 'Номер 101 має історію бронювань і прибирань: деактивуйте його замість видалення.' }),
      'DELETE /api/v1/rooms/r-102': () => json(204),
    })
    renderApp('/rooms')

    await userEvent.click(await screen.findByRole('button', { name: /^101/ }))
    let card = screen.getByRole('dialog', { name: 'Номер 101' })
    await userEvent.click(within(card).getByRole('button', { name: 'Видалити номер' }))
    expect(within(card).getByText('Номер 101 буде видалено назавжди. Видалити?')).toBeInTheDocument()
    await userEvent.click(within(card).getByRole('button', { name: 'Так, видалити' }))
    expect(await within(card).findByText(/деактивуйте його замість видалення/)).toBeInTheDocument()
    await userEvent.click(within(card).getByRole('button', { name: 'Закрити' }))

    await userEvent.click(screen.getByRole('button', { name: /^102/ }))
    card = screen.getByRole('dialog', { name: 'Номер 102' })
    await userEvent.click(within(card).getByRole('button', { name: 'Видалити номер' }))
    await userEvent.click(within(card).getByRole('button', { name: 'Так, видалити' }))

    expect(await screen.findByText('Номер 102 видалено.')).toBeInTheDocument()
    expect(fake.called('DELETE', '/api/v1/rooms/r-102')).toHaveLength(1)
  })

  it('does not offer to add, change or delete rooms to the front desk', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/room-categories': page([]),
      'GET /api/v1/rooms': page(rooms),
      'GET /api/v1/rooms/r-102': room('102'),
    })
    renderApp('/rooms')

    await userEvent.click(await screen.findByRole('button', { name: /^102/ }))
    const card = screen.getByRole('dialog', { name: 'Номер 102' })
    expect(screen.queryByRole('button', { name: 'Додати номер' })).not.toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'Змінити характеристики' })).not.toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'Видалити номер' })).not.toBeInTheDocument()
  })
})
