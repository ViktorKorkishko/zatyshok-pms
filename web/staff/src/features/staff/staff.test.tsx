import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { AuditEntry, StaffAccount } from '../../api/types'
import { hotels, json, kyivId, mockApi, renderApp, signIn } from '../../test/api'

const page = <T,>(items: T[]) => ({ items, page: 1, pageSize: 25, totalCount: items.length, totalPages: 1 })

const roles = [
  { code: 'Administrator', name: 'Адміністратор системи', isHotelBound: false },
  { code: 'Accountant', name: 'Бухгалтер', isHotelBound: false },
  { code: 'Receptionist', name: 'Оператор рецепції', isHotelBound: true },
]

const account = (overrides: Partial<StaffAccount> = {}): StaffAccount => ({
  id: 'u-2',
  email: 'receptionist@zatyshok.ua',
  fullName: 'Мельник Оксана Петрівна',
  role: 'Receptionist',
  roleName: 'Оператор рецепції',
  hotelId: kyivId,
  status: 'Active',
  mustChangePassword: false,
  lockoutEndUtc: null,
  lastLoginAtUtc: '2026-12-08T12:00:00Z',
  createdAtUtc: '2026-12-01T09:00:00Z',
  ...overrides,
})

describe('StaffPage', () => {
  it('creates an account of a hotel role with the hotel, the password going by letter', async () => {
    signIn({ role: 'Administrator', hotelId: null, id: 'u-admin' })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/roles': roles,
      'GET /api/v1/users': page([account()]),
      'POST /api/v1/users': () => json(201, account({ id: 'u-3', email: 'new@zatyshok.ua', mustChangePassword: true })),
    })
    renderApp('/staff')

    await userEvent.click(await screen.findByRole('button', { name: 'Новий співробітник' }))
    const dialog = screen.getByRole('dialog', { name: 'Новий співробітник' })
    await userEvent.type(within(dialog).getByLabelText('Робоча пошта'), 'new@zatyshok.ua')
    await userEvent.type(within(dialog).getByLabelText('ПІБ'), 'Олійник Марія Іванівна')
    await userEvent.selectOptions(within(dialog).getByLabelText('Роль'), 'Receptionist')
    expect(within(dialog).getByText('Ця роль працює в одному готелі')).toBeInTheDocument()
    await userEvent.selectOptions(within(dialog).getByLabelText('Готель'), kyivId)
    await userEvent.click(within(dialog).getByRole('button', { name: 'Створити і надіслати пароль' }))

    expect(await screen.findByText('Обліковий запис створено; тимчасовий пароль надіслано на new@zatyshok.ua.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/users')[0].body).toEqual({
      email: 'new@zatyshok.ua',
      fullName: 'Олійник Марія Іванівна',
      role: 'Receptionist',
      hotelId: kyivId,
    })
  })

  it('blocks an employee from the card of the account after a confirmation', async () => {
    signIn({ role: 'Administrator', hotelId: null, id: 'u-admin' })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/roles': roles,
      'GET /api/v1/users': page([account(), account({ id: 'u-admin', email: 'admin@zatyshok.ua', fullName: 'Романенко Тарас', role: 'Administrator', roleName: 'Адміністратор системи', hotelId: null })]),
      'POST /api/v1/users/u-2/block': () => json(200, account({ status: 'Blocked' })),
    })
    renderApp('/staff')

    const own = await screen.findByRole('row', { name: /Романенко Тарас \(ви\)/ })
    await userEvent.click(within(own).getByRole('button', { name: 'Змінити' }))
    // The administrator does not block or reset the own account.
    expect(screen.queryByRole('button', { name: 'Заблокувати' })).not.toBeInTheDocument()
    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Скасувати' }))

    await userEvent.click(within(screen.getByRole('row', { name: /Мельник Оксана/ })).getByRole('button', { name: 'Змінити' }))
    await userEvent.click(within(screen.getByRole('dialog', { name: /receptionist@zatyshok.ua/ })).getByRole('button', { name: 'Заблокувати' }))
    const confirm = screen.getByRole('dialog', { name: 'Заблокувати обліковий запис?' })
    await userEvent.click(within(confirm).getByRole('button', { name: 'Заблокувати' }))

    expect(await screen.findByText('Мельник Оксана Петрівна: заблоковано.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/users/u-2/block')).toHaveLength(1)
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })
})

describe('AuditPage', () => {
  const entry = (overrides: Partial<AuditEntry> = {}): AuditEntry => ({
    id: 'a-1',
    occurredAtUtc: '2026-12-08T12:00:00Z',
    userId: 'u-5',
    userName: 'Кравчук Наталія Василівна',
    hotelId: kyivId,
    action: 'StatusChange',
    entityType: 'Room',
    entityId: '33333333-3333-3333-3333-333333330002',
    changes: { Status: ['OutOfOrder', 'Dirty'] },
    correlationId: null,
    ...overrides,
  })

  it('shows who changed what and narrows the log to one room', async () => {
    signIn({ role: 'HotelManager' })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/audit-logs': page([
        entry(),
        entry({ id: 'a-2', action: 'LoginFailed', userId: null, userName: null, entityType: 'User', entityId: null, changes: null }),
      ]),
    })
    renderApp('/audit')

    const row = await screen.findByRole('row', { name: /Кравчук Наталія Василівна.*Зміна статусу.*Номер 33333333…/ })
    expect(within(row).getByText('Стан:')).toBeInTheDocument()
    expect(within(row).getByText('На ремонті → Потребує прибирання', { exact: false })).toBeInTheDocument()
    expect(screen.getByRole('row', { name: /невідомий.*Невдалий вхід/ })).toBeInTheDocument()
    // The manager has no choice of hotel: the API gives the own hotel.
    expect(screen.queryByLabelText('Готель')).not.toBeInTheDocument()

    await userEvent.click(within(row).getByRole('button', { name: 'Номер 33333333…' }))
    const last = fake.called('GET', '/api/v1/audit-logs').at(-1)!.query
    expect([last.get('entityType'), last.get('entityId')]).toEqual(['Room', '33333333-3333-3333-3333-333333330002'])
    expect(screen.getByRole('button', { name: 'Лише номер 33333333… ×' })).toBeInTheDocument()
  })
})
