import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { HousekeepingTask, MaintenanceIssue, Room } from '../../api/types'
import { hotels, json, kyivId, mockApi, renderApp, signIn } from '../../test/api'

const page = <T,>(items: T[]) => ({ items, page: 1, pageSize: 100, totalCount: items.length, totalPages: 1 })

const task = (overrides: Partial<HousekeepingTask> = {}): HousekeepingTask => ({
  id: 't-1',
  hotelId: kyivId,
  roomId: 'r-201',
  roomNumber: '201',
  bookingId: 'b-1',
  type: 'AfterDeparture',
  status: 'Assigned',
  priority: 2,
  dueAtUtc: null,
  assignedToUserId: 'u-hk',
  assigneeName: 'Бондар Галина Степанівна',
  createdByUserId: null,
  notes: null,
  createdAtUtc: '2026-12-08T10:00:00Z',
  assignedAtUtc: '2026-12-08T10:05:00Z',
  startedAtUtc: null,
  completedAtUtc: null,
  cancelledAtUtc: null,
  ...overrides,
})

const room = (overrides: Partial<Room> = {}): Room => ({
  id: 'r-102',
  hotelId: kyivId,
  number: '102',
  floor: 1,
  roomCategoryId: 'c-std',
  roomCategoryName: 'Standard',
  capacity: 2,
  amenities: null,
  notes: null,
  status: 'Free',
  isActive: true,
  ...overrides,
})

const issue = (overrides: Partial<MaintenanceIssue> = {}): MaintenanceIssue => ({
  id: 'm-1',
  hotelId: kyivId,
  roomId: 'r-201',
  roomNumber: '201',
  housekeepingTaskId: 't-1',
  description: 'Протікає змішувач.',
  reportedByUserId: 'u-hk',
  reportedByName: 'Бондар Галина Степанівна',
  reportedAtUtc: '2026-12-08T11:00:00Z',
  isOpen: true,
  resolvedByUserId: null,
  resolvedByName: null,
  resolvedAtUtc: null,
  resolutionNote: null,
  shortage: [],
  ...overrides,
})

describe('MyTasksPage', () => {
  it('takes a cleaning in two taps and reports a fault found in the room', async () => {
    signIn({ role: 'Housekeeper', id: 'u-hk' })
    let current = task()
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/housekeeping-tasks': () => json(200, page([current])),
      'POST /api/v1/housekeeping-tasks/t-1/start': () => {
        current = task({ status: 'InProgress', startedAtUtc: '2026-12-08T11:00:00Z' })
        return json(200, current)
      },
      'POST /api/v1/maintenance-issues': () => json(201, issue()),
      'POST /api/v1/housekeeping-tasks/t-1/complete': () => {
        current = task({ status: 'Done', completedAtUtc: new Date().toISOString() })
        return json(200, current)
      },
    })
    renderApp('/')

    const card = await screen.findByRole('listitem')
    expect(within(card).getByText('201')).toBeInTheDocument()
    expect(within(card).getByText('Прибирання після виїзду')).toBeInTheDocument()
    await userEvent.click(within(card).getByRole('button', { name: 'Почати' }))
    await userEvent.click(await within(card).findByRole('button', { name: 'Несправність' }))
    const dialog = screen.getByRole('dialog', { name: 'Несправність у номері 201' })
    await userEvent.type(within(dialog).getByLabelText('Що несправно'), 'Протікає змішувач.')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Вивести на ремонт' }))
    expect(await screen.findByText('Номер 201 виведено на ремонт.')).toBeInTheDocument()
    await userEvent.click(within(card).getByRole('button', { name: 'Готово' }))

    expect(await screen.findByText('Номер 201 прибрано; він лишається на ремонті.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/maintenance-issues')[0].body).toEqual({
      roomId: 'r-201',
      description: 'Протікає змішувач.',
      housekeepingTaskId: 't-1',
    })
    expect(await screen.findByText('Виконано сьогодні · 1')).toBeInTheDocument()
    expect(screen.getByText('Завдань немає. Нові з’являться тут самі.')).toBeInTheDocument()
  })
})

describe('HousekeepingPage', () => {
  it('creates a deep cleaning and assigns it to the only housekeeper of the hotel', async () => {
    signIn({ role: 'HeadHousekeeper' })
    const created = task({ id: 't-2', roomId: 'r-102', roomNumber: '102', type: 'Deep', status: 'New', priority: 1, bookingId: null, assignedToUserId: null, assigneeName: null, createdByUserId: 'u-head' })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/housekeeping-tasks': page([]),
      'GET /api/v1/housekeeping-tasks/housekeepers': [{ id: 'u-hk', fullName: 'Бондар Галина Степанівна' }],
      'GET /api/v1/rooms': page([room()]),
      'POST /api/v1/housekeeping-tasks': () => json(201, created),
      'POST /api/v1/housekeeping-tasks/t-2/assign': () =>
        json(200, { ...created, status: 'Assigned', assignedToUserId: 'u-hk', assigneeName: 'Бондар Галина Степанівна' }),
    })
    renderApp('/housekeeping')

    await userEvent.click(await screen.findByRole('button', { name: 'Нове завдання' }))
    const form = screen.getByRole('dialog', { name: 'Нове завдання на прибирання' })
    await userEvent.selectOptions(within(form).getByLabelText('Номер'), await within(form).findByRole('option', { name: '102 · вільний' }))
    await userEvent.selectOptions(within(form).getByLabelText('Тип'), 'Deep')
    await userEvent.selectOptions(within(form).getByLabelText('Пріоритет'), '1')
    await userEvent.click(within(form).getByRole('button', { name: 'Створити і призначити' }))

    const assign = await screen.findByRole('dialog', { name: 'Номер 102: хто прибиратиме' })
    expect(within(assign).getByLabelText('Бондар Галина Степанівна')).toBeChecked()
    await userEvent.click(within(assign).getByRole('button', { name: 'Призначити' }))

    expect(await screen.findByText('Номер 102: завдання отримала Бондар Галина Степанівна.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/housekeeping-tasks')[0].body).toEqual({
      roomId: 'r-102',
      type: 'Deep',
      priority: 1,
      dueAtUtc: null,
      notes: null,
    })
    expect(fake.called('POST', '/api/v1/housekeeping-tasks/t-2/assign')[0].body).toEqual({ assignedToUserId: 'u-hk' })
  })

  it('reassigns a task in progress and offers no actions for a finished one', async () => {
    signIn({ role: 'HeadHousekeeper' })
    mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/housekeeping-tasks': page([
        task({ status: 'InProgress' }),
        task({ id: 't-3', roomNumber: '101', status: 'Done' }),
      ]),
      'GET /api/v1/housekeeping-tasks/housekeepers': [],
    })
    renderApp('/housekeeping')

    const rows = await screen.findAllByRole('row')
    expect(within(rows[1]).getByRole('button', { name: 'Перепризначити' })).toBeInTheDocument()
    expect(within(rows[2]).queryByRole('button')).not.toBeInTheDocument()
  })
})

describe('MaintenancePage', () => {
  it('returns a repaired room to service with what was done', async () => {
    signIn({ role: 'HotelManager' })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/maintenance-issues': page([issue()]),
      'POST /api/v1/maintenance-issues/m-1/resolve': () => json(200, issue({ isOpen: false })),
    })
    renderApp('/maintenance')

    await userEvent.click(await screen.findByRole('button', { name: 'Повернути в експлуатацію' }))
    const dialog = screen.getByRole('dialog', { name: 'Повернути номер 201 в експлуатацію' })
    await userEvent.type(within(dialog).getByLabelText('Що зроблено'), 'Замінено картридж.')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Повернути в експлуатацію' }))

    expect(await screen.findByText(/Номер 201 повернуто в експлуатацію/)).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/maintenance-issues/m-1/resolve')[0].body).toEqual({ resolutionNote: 'Замінено картридж.' })
    expect(fake.called('GET', '/api/v1/maintenance-issues')[0].query.get('isOpen')).toBe('true')
  })

  it('keeps the dialog open with the nights left without a room after a fault', async () => {
    signIn({ role: 'HotelManager' })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/maintenance-issues': page([]),
      'GET /api/v1/rooms': page([room()]),
      'POST /api/v1/maintenance-issues': () =>
        json(201, issue({ roomId: 'r-102', roomNumber: '102', housekeepingTaskId: null, shortage: [{ night: '2026-12-20', rooms: 1, bookings: 2 }] })),
    })
    renderApp('/maintenance')

    await userEvent.click(await screen.findByRole('button', { name: 'Повідомити про несправність' }))
    const form = screen.getByRole('dialog', { name: 'Несправність номера' })
    await within(form).findByRole('option', { name: /^102/ })
    await userEvent.selectOptions(within(form).getByLabelText('Номер'), 'r-102')
    await userEvent.type(within(form).getByLabelText('Що несправно'), 'Не працює кондиціонер.')
    await userEvent.click(within(form).getByRole('button', { name: 'Вивести на ремонт' }))

    const warning = await screen.findByRole('dialog', { name: 'Номер 102 виведено на ремонт' })
    expect(within(warning).getByText(/на 1 ніч з найближчих 30/)).toBeInTheDocument()
    expect(within(warning).getByRole('row', { name: '20.12.2026 – 21.12.2026 2 1' })).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/maintenance-issues')[0].body).toEqual({
      roomId: 'r-102',
      description: 'Не працює кондиціонер.',
      housekeepingTaskId: null,
    })
    await userEvent.click(within(warning).getByRole('button', { name: 'Зрозуміло' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('shows the housekeeper the faults without the return to service', async () => {
    signIn({ role: 'Housekeeper' })
    mockApi({ 'GET /api/v1/hotels': hotels, 'GET /api/v1/maintenance-issues': page([issue()]) })
    renderApp('/maintenance')

    expect(await screen.findByText('Протікає змішувач.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Повернути в експлуатацію' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Повідомити про несправність' })).toBeInTheDocument()
  })
})
