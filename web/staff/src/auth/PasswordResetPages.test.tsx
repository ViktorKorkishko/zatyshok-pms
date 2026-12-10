import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { json, mockApi, renderApp } from '../test/api'

describe('ForgotPasswordPage', () => {
  it('asks for the link from the sign-in page and does not tell whether the address is known', async () => {
    const fake = mockApi({ 'POST /api/v1/auth/forgot-password': () => json(202) })
    renderApp('/login')

    await userEvent.click(screen.getByRole('link', { name: 'Забули пароль?' }))
    await userEvent.type(await screen.findByLabelText('Електронна пошта'), ' manager@zatyshok.ua ')
    await userEvent.click(screen.getByRole('button', { name: 'Надіслати посилання' }))

    expect(await screen.findByText(/Якщо цю адресу зареєстровано, на неї надіслано лист/)).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/auth/forgot-password')[0].body).toEqual({ email: 'manager@zatyshok.ua' })
  })
})

describe('ResetPasswordPage', () => {
  it('sets the new password by the link and sends the employee to sign in with it', async () => {
    const fake = mockApi({ 'POST /api/v1/auth/reset-password': () => json(204) })
    renderApp('/reset-password?token=abc-123')

    await userEvent.type(screen.getByLabelText('Новий пароль'), 'Новий-пароль-2027')
    await userEvent.type(screen.getByLabelText('Новий пароль ще раз'), 'Новий-пароль-2027')
    await userEvent.click(screen.getByRole('button', { name: 'Зберегти пароль' }))

    expect(await screen.findByText('Пароль змінено. Увійдіть з новим паролем.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Увійти' })).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/auth/reset-password')[0].body).toEqual({ token: 'abc-123', newPassword: 'Новий-пароль-2027' })
  })

  it('does not send two different passwords', async () => {
    const fake = mockApi({})
    renderApp('/reset-password?token=abc-123')

    await userEvent.type(screen.getByLabelText('Новий пароль'), 'Новий-пароль-2027')
    await userEvent.type(screen.getByLabelText('Новий пароль ще раз'), 'Інший-пароль-2027')
    await userEvent.click(screen.getByRole('button', { name: 'Зберегти пароль' }))

    expect(screen.getByText('Паролі не збігаються.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/auth/reset-password')).toHaveLength(0)
  })

  it('offers a new letter when the link has expired', async () => {
    mockApi({
      'POST /api/v1/auth/reset-password': () =>
        json(400, {
          title: 'Некоректний запит',
          errors: { token: ['Посилання для відновлення пароля недійсне, прострочене або вже використане. Запросіть новий лист.'] },
        }),
    })
    renderApp('/reset-password?token=old')

    await userEvent.type(screen.getByLabelText('Новий пароль'), 'Новий-пароль-2027')
    await userEvent.type(screen.getByLabelText('Новий пароль ще раз'), 'Новий-пароль-2027')
    await userEvent.click(screen.getByRole('button', { name: 'Зберегти пароль' }))

    expect(await screen.findByText(/Посилання для відновлення пароля недійсне/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Запросити новий лист' })).toHaveAttribute('href', '/forgot-password')
  })
})
