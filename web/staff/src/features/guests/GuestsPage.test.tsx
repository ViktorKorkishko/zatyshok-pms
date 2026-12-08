import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { hotels, json, mockApi, renderApp, signIn } from '../../test/api'

const empty = { items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 0 }

describe('GuestsPage', () => {
  it('shows the errors of the API next to the fields of a new guest', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({
      'GET /api/v1/guests': empty,
      'GET /api/v1/hotels': hotels,
      'POST /api/v1/guests': () =>
        json(400, {
          title: 'Запит містить помилки',
          detail: 'Перевірте значення полів, перелічених в errors.',
          errors: { lastName: ['Вкажіть прізвище гостя.'], phone: ['Вкажіть телефон або електронну пошту гостя.'] },
        }),
    })
    renderApp('/guests')

    await userEvent.click(await screen.findByRole('button', { name: 'Новий гість' }))
    await userEvent.click(screen.getByRole('button', { name: 'Додати гостя' }))

    expect(await screen.findByText('Вкажіть прізвище гостя.')).toBeInTheDocument()
    expect(screen.getByLabelText('Прізвище')).toHaveAttribute('aria-invalid', 'true')
    expect(screen.getByLabelText('Телефон')).toHaveAccessibleDescription('Вкажіть телефон або електронну пошту гостя.')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('sends a new guest without a document when none is chosen', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({
      'GET /api/v1/guests': empty,
      'GET /api/v1/hotels': hotels,
      'POST /api/v1/guests': () => json(201, { id: 'g-9', fullName: 'Мельничук Ольга' }),
    })
    renderApp('/guests')

    await userEvent.click(await screen.findByRole('button', { name: 'Новий гість' }))
    await userEvent.type(screen.getByLabelText('Прізвище'), 'Мельничук')
    await userEvent.type(screen.getByLabelText("Ім'я"), 'Ольга')
    await userEvent.type(screen.getByLabelText('Телефон'), '+380671234567')
    await userEvent.click(screen.getByRole('button', { name: 'Додати гостя' }))

    expect(await screen.findByText('Гостя Мельничук Ольга додано.')).toBeInTheDocument()
    expect(fake.called('POST', '/api/v1/guests')[0].body).toMatchObject({
      lastName: 'Мельничук',
      firstName: 'Ольга',
      phone: '+380671234567',
      documentType: null,
      documentNumber: null,
    })
  })
})
