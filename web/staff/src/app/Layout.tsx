import { useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import { Link, NavLink, Outlet, useNavigate } from 'react-router'
import { api } from '../api/client'
import { useHotelName } from '../api/lookups'
import { menuFor, roleNames } from '../auth/roles'
import { sessionStore, useUser } from '../auth/session'
import { appVersion } from '../version'

/**
 * The frame of every page: the menu of the role, the hotel or the network, the employee and the exit.
 * «/» moves the focus to the search field of the page, if it has one (NFR-11).
 */
export function Layout() {
  const user = useUser()
  const hotelName = useHotelName(user.hotelId)
  const queryClient = useQueryClient()
  const navigate = useNavigate()

  useEffect(() => {
    function onKey(event: KeyboardEvent) {
      const target = event.target as HTMLElement | null
      const typing = target?.closest('input, textarea, select, [contenteditable="true"]')
      if (event.key === '/' && !typing && !event.ctrlKey && !event.altKey && !event.metaKey) {
        const search = document.querySelector<HTMLInputElement>('[data-search]')
        if (search) {
          event.preventDefault()
          search.focus()
          search.select()
        }
      }
    }

    document.addEventListener('keydown', onKey)
    return () => document.removeEventListener('keydown', onKey)
  }, [])

  async function signOut() {
    const refreshToken = sessionStore.get()?.refreshToken
    if (refreshToken) {
      // The token is revoked on the server; the exit happens even if the server does not answer.
      await api.POST('/api/v1/auth/logout', { body: { refreshToken } }).catch(() => undefined)
    }

    sessionStore.clear('signedOut')
    queryClient.clear()
    navigate('/login', { replace: true })
  }

  const menu = menuFor(user.role)
  return (
    <div className="shell">
      <header className="topbar">
        <Link to="/" className="brand">
          <span className="brand-mark" aria-hidden="true" />
          Затишок
        </Link>
        <span className="topbar-hotel">{user.hotelId ? (hotelName ?? 'Готель') : 'Уся мережа'}</span>
        <div className="topbar-user">
          <span>
            <strong>{user.fullName ?? user.email}</strong>
            <span className="muted"> · {roleNames[user.role] ?? user.role}</span>
          </span>
          <Link to="/change-password">Пароль</Link>
          <button type="button" className="btn btn-ghost" onClick={signOut}>
            Вийти
          </button>
        </div>
      </header>
      {user.mustChangePassword ? null : (
        <nav className="sidebar" aria-label="Розділи">
          {menu.map((item) => (
            <NavLink key={item.to} to={item.to} className="nav-link">
              {item.label}
            </NavLink>
          ))}
          <span className="app-version">Версія {appVersion}</span>
        </nav>
      )}
      <main className="content">
        <Outlet />
      </main>
    </div>
  )
}
