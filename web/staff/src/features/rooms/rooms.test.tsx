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
})
