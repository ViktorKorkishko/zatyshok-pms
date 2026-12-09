import { QueryClientProvider } from '@tanstack/react-query'
import { render } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { vi } from 'vitest'
import type { SignedInUser } from '../api/types'
import { AppRoutes } from '../app/App'
import { createQueryClient } from '../app/queryClient'
import { sessionStore } from '../auth/session'
import { ToastProvider } from '../ui/toasts'

export const kyivId = '22222222-2222-2222-2222-222222222201'

/** An answer of the API: JSON for data, application/problem+json for an error. */
export function json(status: number, body?: unknown): Response {
  if (body === undefined) {
    return new Response(null, { status })
  }

  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': status >= 400 ? 'application/problem+json' : 'application/json' },
  })
}

export interface Call {
  method: string
  path: string
  query: URLSearchParams
  body: unknown
  authorization: string | null
}

type Handler = (call: Call) => Response | Promise<Response>

/**
 * Replaces fetch with a fake API: «METHOD /path» → data (200) or a handler. Every request is recorded; a request
 * without a route gets 404, so a test sees what the page asked for.
 */
export function mockApi(routes: Record<string, unknown>) {
  const calls: Call[] = []
  const fetchMock = vi.fn(async (request: Request) => {
    const url = new URL(request.url)
    const text = await request.clone().text()
    const call: Call = {
      method: request.method,
      path: url.pathname,
      query: url.searchParams,
      body: text ? JSON.parse(text) : undefined,
      authorization: request.headers.get('Authorization'),
    }
    calls.push(call)
    const route = routes[`${request.method} ${url.pathname}`]
    if (route === undefined) {
      return json(404, { title: 'Не знайдено', detail: `Немає відповіді для ${request.method} ${url.pathname}` })
    }

    return typeof route === 'function' ? (route as Handler)(call) : json(200, route)
  })
  vi.stubGlobal('fetch', fetchMock)
  return { calls, fetchMock, called: (method: string, path: string) => calls.filter((c) => c.method === method && c.path === path) }
}

const inAnHour = () => new Date(Date.now() + 3_600_000).toISOString()

export function signIn(user: Partial<SignedInUser> & { role: string }) {
  sessionStore.set({
    accessToken: 'access-1',
    accessTokenExpiresAtUtc: inAnHour(),
    refreshToken: 'refresh-1',
    refreshTokenExpiresAtUtc: inAnHour(),
    user: {
      id: '11111111-1111-1111-1111-111111111102',
      email: 'staff@zatyshok.ua',
      isStaff: true,
      hotelId: kyivId,
      fullName: 'Мельник Оксана Петрівна',
      mustChangePassword: false,
      ...user,
    },
  })
}

/** The whole workplace at a path, as the browser would open it. */
export function renderApp(path: string) {
  const client = createQueryClient()
  return render(
    <QueryClientProvider client={client}>
      <ToastProvider>
        <MemoryRouter initialEntries={[path]}>
          <AppRoutes />
        </MemoryRouter>
      </ToastProvider>
    </QueryClientProvider>,
  )
}

export const hotels = {
  items: [
    { id: kyivId, name: 'Затишок Київ', city: 'Київ', address: 'вул. Хрещатик, 1', stars: 4, timeZoneId: 'Europe/Kyiv', phone: null, email: null, isActive: true, cancellationDeadlineDaysBefore: 1, cancellationDeadlineTime: '18:00:00', checkInTime: '14:00:00', checkOutTime: '12:00:00' },
  ],
  page: 1,
  pageSize: 100,
  totalCount: 1,
  totalPages: 1,
}
