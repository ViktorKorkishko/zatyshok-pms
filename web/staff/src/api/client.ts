import createClient from 'openapi-fetch'
import { sessionStore } from '../auth/session'
import { ApiError, NetworkError } from './errors'
import type { paths } from './schema'
import type { Session } from './types'

/** The access token is renewed this long before it expires, so a request does not start with a stale one. */
const renewBeforeMs = 30_000

const authPaths = ['/api/v1/auth/login', '/api/v1/auth/refresh', '/api/v1/auth/logout']

/** The origin of the page: in development Vite passes /api to the API, in production nginx does. */
function baseUrl(): string {
  return globalThis.location?.origin ?? 'http://localhost'
}

let refreshing: Promise<boolean> | null = null

/**
 * Renews the session with the refresh token (FR-01). Requests that fail at the same moment wait for one renewal:
 * the API rotates the refresh token, so a second renewal with the old token would end the session.
 * Gives false when the session cannot be renewed; a refused token ends the session.
 */
export function refreshSession(): Promise<boolean> {
  if (!refreshing) {
    refreshing = renew().finally(() => {
      refreshing = null
    })
  }

  return refreshing
}

async function renew(): Promise<boolean> {
  const session = sessionStore.get()
  if (!session) {
    return false
  }

  let response: Response
  try {
    response = await globalThis.fetch(
      new Request(`${baseUrl()}/api/v1/auth/refresh`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ refreshToken: session.refreshToken }),
      }),
    )
  } catch {
    // The network is lost: the session stays, the request reports the network error.
    return false
  }

  if (!response.ok) {
    sessionStore.clear('expired')
    return false
  }

  sessionStore.set((await response.json()) as Session)
  return true
}

function withToken(request: Request): Request {
  const token = sessionStore.get()?.accessToken
  if (token) {
    request.headers.set('Authorization', `Bearer ${token}`)
  }

  return request
}

async function send(request: Request): Promise<Response> {
  try {
    return await globalThis.fetch(request)
  } catch {
    throw new NetworkError()
  }
}

/**
 * fetch with the access token: renews it shortly before it expires, and after a 401 renews it once and repeats the
 * request. When the renewal fails, the 401 goes to the caller and the session is already closed.
 */
export async function authFetch(request: Request): Promise<Response> {
  const path = new URL(request.url).pathname
  if (authPaths.includes(path)) {
    return send(request)
  }

  const session = sessionStore.get()
  if (session && Date.parse(session.accessTokenExpiresAtUtc) - Date.now() < renewBeforeMs) {
    await refreshSession()
  }

  const repeat = request.clone()
  const response = await send(withToken(request))
  if (response.status !== 401 || !sessionStore.get()) {
    return response
  }

  return (await refreshSession()) ? send(withToken(repeat)) : response
}

/** Typed client of the API: paths, parameters and bodies come from the OpenAPI document (schema.d.ts). */
export const api = createClient<paths>({
  baseUrl: baseUrl(),
  fetch: authFetch,
})

/** The data of a successful answer; an error answer becomes ApiError with the Ukrainian text of the API. */
export async function unwrap<T>(call: Promise<{ data?: T; error?: unknown; response: Response }>): Promise<T> {
  const { data, error, response } = await call
  if (!response.ok) {
    throw new ApiError(response.status, error)
  }

  return data as T
}
