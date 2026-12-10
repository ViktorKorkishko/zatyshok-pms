import { describe, expect, it } from 'vitest'
import { sessionStore } from '../auth/session'
import { json, mockApi, signIn } from '../test/api'
import { api, unwrap } from './client'
import { ApiError, gatewayMessage, isGatewayError } from './errors'

const renewed = (token: string) => ({
  accessToken: token,
  accessTokenExpiresAtUtc: new Date(Date.now() + 3_600_000).toISOString(),
  refreshToken: `refresh-of-${token}`,
  refreshTokenExpiresAtUtc: new Date(Date.now() + 86_400_000).toISOString(),
  user: sessionStore.get()!.user,
})

describe('authFetch', () => {
  it('sends the access token of the session', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({ 'GET /api/v1/hotels': { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 } })

    await unwrap(api.GET('/api/v1/hotels'))

    expect(fake.calls[0].authorization).toBe('Bearer access-1')
  })

  it('renews the session once after a 401 and repeats the request with the new token', async () => {
    signIn({ role: 'Receptionist' })
    const fake = mockApi({
      'GET /api/v1/rooms': (call: { authorization: string | null }) =>
        call.authorization === 'Bearer access-2'
          ? json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 })
          : json(401, { title: 'Потрібно увійти' }),
      'POST /api/v1/auth/refresh': () => json(200, renewed('access-2')),
    })

    await unwrap(api.GET('/api/v1/rooms'))

    expect(fake.called('POST', '/api/v1/auth/refresh')).toHaveLength(1)
    expect(fake.called('POST', '/api/v1/auth/refresh')[0].body).toEqual({ refreshToken: 'refresh-1' })
    expect(sessionStore.get()?.refreshToken).toBe('refresh-of-access-2')
  })

  it('renews the session once for requests that fail at the same time', async () => {
    signIn({ role: 'Receptionist' })
    const empty = { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 }
    const fake = mockApi({
      'GET /api/v1/rooms': (call: { authorization: string | null }) =>
        call.authorization === 'Bearer access-2' ? json(200, empty) : json(401),
      'GET /api/v1/guests': (call: { authorization: string | null }) =>
        call.authorization === 'Bearer access-2' ? json(200, empty) : json(401),
      'POST /api/v1/auth/refresh': () => json(200, renewed('access-2')),
    })

    await Promise.all([unwrap(api.GET('/api/v1/rooms')), unwrap(api.GET('/api/v1/guests'))])

    // The API rotates the refresh token: a second renewal with the old one would end the session.
    expect(fake.called('POST', '/api/v1/auth/refresh')).toHaveLength(1)
  })

  it('ends the session when the refresh token is refused', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({
      'GET /api/v1/rooms': () => json(401, { title: 'Потрібно увійти' }),
      'POST /api/v1/auth/refresh': () => json(401, { title: 'Потрібно увійти', detail: 'Сесія завершилася.' }),
    })

    const error = await unwrap(api.GET('/api/v1/rooms')).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).status).toBe(401)
    expect(sessionStore.get()).toBeNull()
    expect(sessionStore.takeEndReason()).toBe('expired')
  })

  it('renews an access token that is about to expire before the request', async () => {
    signIn({ role: 'Receptionist' })
    sessionStore.set({ ...sessionStore.get()!, accessTokenExpiresAtUtc: new Date(Date.now() + 5_000).toISOString() })
    const fake = mockApi({
      'POST /api/v1/auth/refresh': () => json(200, renewed('access-2')),
      'GET /api/v1/hotels': { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 },
    })

    await unwrap(api.GET('/api/v1/hotels'))

    expect(fake.calls.map((c) => c.path)).toEqual(['/api/v1/auth/refresh', '/api/v1/hotels'])
    expect(fake.calls[1].authorization).toBe('Bearer access-2')
  })
})

describe('unwrap', () => {
  it('turns ProblemDetails into ApiError with the Ukrainian text and the errors by field', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({
      'POST /api/v1/guests': () =>
        json(400, {
          title: 'Некоректний запит',
          detail: 'Перевірте виділені поля.',
          errors: { lastName: ['Вкажіть прізвище.'] },
          correlationId: 'abc',
        }),
    })

    const error = (await unwrap(
      api.POST('/api/v1/guests', { body: { lastName: '', firstName: 'Олена' } }),
    ).catch((e: unknown) => e)) as ApiError

    expect(error.message).toBe('Перевірте виділені поля.')
    expect(error.fieldError('LastName')).toBe('Вкажіть прізвище.')
    expect(error.correlationId).toBe('abc')
  })

  it('tells what to do when the web server answers that the API is down', async () => {
    signIn({ role: 'Receptionist' })
    mockApi({
      'GET /api/v1/rooms': () =>
        new Response('<html><body><h1>502 Bad Gateway</h1></body></html>', { status: 502, headers: { 'Content-Type': 'text/html' } }),
    })

    const error = await unwrap(api.GET('/api/v1/rooms')).catch((e: unknown) => e)

    expect(isGatewayError(error)).toBe(true)
    expect((error as ApiError).message).toBe(gatewayMessage)
    expect(gatewayMessage).toMatch(/паперовим журналом/)
  })
})
