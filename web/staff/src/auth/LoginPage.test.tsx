import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { hotels, json, mockApi, renderApp } from '../test/api'
import { appVersion } from '../version'
import { sessionStore } from './session'

const session = (role: string, isStaff = true, mustChangePassword = false) => ({
  accessToken: 'access-1',
  accessTokenExpiresAtUtc: new Date(Date.now() + 3_600_000).toISOString(),
  refreshToken: 'refresh-1',
  refreshTokenExpiresAtUtc: new Date(Date.now() + 86_400_000).toISOString(),
  user: { id: 'u-1', email: 'manager@zatyshok.ua', role, isStaff, hotelId: null, fullName: 'Ткаченко Дмитро', mustChangePassword },
})

async function signInWith(email: string, password: string) {
  await userEvent.type(screen.getByLabelText('Електронна пошта'), email)
  await userEvent.type(screen.getByLabelText('Пароль'), password)
  await userEvent.click(screen.getByRole('button', { name: 'Увійти' }))
}

describe('LoginPage', () => {
  it('opens the start page of the role after the sign-in', async () => {
    const fake = mockApi({
      'POST /api/v1/auth/login': () => json(200, session('Executive')),
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/reports/occupancy': () => json(500, { title: 'Збій' }),
    })
    renderApp('/login')

    await signInWith('executive@zatyshok.ua', 'Zatyshok2026!')

    expect(await screen.findByRole('heading', { name: 'Звіти' })).toBeInTheDocument()
    expect(screen.getByText(`Версія ${appVersion}`)).toBeInTheDocument()
    expect(sessionStore.get()?.user.role).toBe('Executive')
    expect(fake.called('POST', '/api/v1/auth/login')[0].body).toEqual({
      email: 'executive@zatyshok.ua',
      password: 'Zatyshok2026!',
    })
  })

  it('shows the refusal of the API', async () => {
    mockApi({
      'POST /api/v1/auth/login': () =>
        json(401, { title: 'Потрібно увійти', detail: 'Невірна пошта або пароль.' }),
    })
    renderApp('/login')

    await signInWith('manager@zatyshok.ua', 'wrong-password')

    expect(await screen.findByRole('alert')).toHaveTextContent('Невірна пошта або пароль.')
    expect(sessionStore.get()).toBeNull()
  })

  it('does not let a guest into the staff workplace and closes the guest session', async () => {
    const fake = mockApi({
      'POST /api/v1/auth/login': () => json(200, session('Guest', false)),
      'POST /api/v1/auth/logout': () => json(204),
    })
    renderApp('/login')

    await signInWith('guest@example.com', 'Guest-password-1')

    expect(await screen.findByRole('alert')).toHaveTextContent('Цей вхід — для працівників мережі.')
    expect(fake.called('POST', '/api/v1/auth/logout')[0].body).toEqual({ refreshToken: 'refresh-1' })
    expect(sessionStore.get()).toBeNull()
  })

  it('sends an employee with a temporary password to the password change', async () => {
    mockApi({ 'POST /api/v1/auth/login': () => json(200, session('Receptionist', true, true)), 'GET /api/v1/hotels': { items: [], page: 1, pageSize: 100, totalCount: 0, totalPages: 0 } })
    renderApp('/login')

    await signInWith('new.receptionist@zatyshok.ua', 'Temporary-1')

    expect(await screen.findByRole('heading', { name: 'Зміна пароля' })).toBeInTheDocument()
    expect(screen.getByText(/Ви увійшли з тимчасовим паролем/)).toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Розділи' })).not.toBeInTheDocument()
  })

  it('says that the session has expired', async () => {
    sessionStore.clear('expired')
    mockApi({})
    renderApp('/bookings')

    expect(await screen.findByText('Сесія завершилася. Увійдіть знову.')).toBeInTheDocument()
  })
})
