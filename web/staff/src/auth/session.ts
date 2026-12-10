import { useSyncExternalStore } from 'react'
import type { Session } from '../api/types'

/**
 * The session of the signed-in employee: the short access token, the refresh token and the user. It is kept in
 * sessionStorage, so a reload keeps the employee signed in, while closing the tab or the browser on a shared
 * reception computer ends the session (NFR-07). Nothing is written to localStorage.
 */
const storageKey = 'zatyshok.staff.session'

/** Why the session ended, for the message on the sign-in page. */
export type EndReason = 'signedOut' | 'expired' | 'passwordReset'

let current: Session | null = read()
let endReason: EndReason | null = null
const listeners = new Set<() => void>()

function read(): Session | null {
  try {
    const text = sessionStorage.getItem(storageKey)
    return text ? (JSON.parse(text) as Session) : null
  } catch {
    return null
  }
}

function emit() {
  listeners.forEach((listener) => listener())
}

export const sessionStore = {
  get: (): Session | null => current,

  set(session: Session) {
    current = session
    endReason = null
    sessionStorage.setItem(storageKey, JSON.stringify(session))
    emit()
  },

  clear(reason: EndReason) {
    current = null
    endReason = reason
    sessionStorage.removeItem(storageKey)
    emit()
  },

  /** The reason of the last end of the session, once: the sign-in page shows it and forgets it. */
  takeEndReason(): EndReason | null {
    const reason = endReason
    endReason = null
    return reason
  },

  subscribe(listener: () => void) {
    listeners.add(listener)
    return () => listeners.delete(listener)
  },

  /** For tests: reads the storage again, as a new page would. */
  reload() {
    current = read()
    emit()
  },
}

/** The current session; the component renders again when it changes. */
export function useSession(): Session | null {
  return useSyncExternalStore(sessionStore.subscribe, sessionStore.get)
}

/** The signed-in user; only for pages behind the sign-in, where a session exists. */
export function useUser() {
  const session = useSession()
  if (!session) {
    throw new Error('useUser needs a signed-in user')
  }

  return session.user
}
