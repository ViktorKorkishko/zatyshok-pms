import type { ReactNode } from 'react'
import { Link, Navigate, useLocation } from 'react-router'
import { allows, homeFor, type Permission } from '../auth/roles'
import { useSession, useUser } from '../auth/session'
import { PageHeader } from '../ui/controls'

/** Pages behind the sign-in; with a temporary password only the password change is open. */
export function RequireAuth({ children }: { children: ReactNode }) {
  const session = useSession()
  const location = useLocation()
  if (!session) {
    return <Navigate to="/login" state={{ from: location.pathname + location.search }} replace />
  }

  if (session.user.mustChangePassword && location.pathname !== '/change-password') {
    return <Navigate to="/change-password" replace />
  }

  return children
}

/** A page of the roles that have the permission; another role sees a message, the API would refuse it anyway. */
export function RequirePermission({ permission, children }: { permission: Permission; children: ReactNode }) {
  const user = useUser()
  return allows(user.role, permission) ? children : <NoAccess />
}

export function NoAccess() {
  const user = useUser()
  return (
    <section>
      <PageHeader title="Немає доступу" />
      <p>Цей розділ недоступний для вашої ролі.</p>
      <Link to={homeFor(user.role)}>На головну сторінку</Link>
    </section>
  )
}

export function NotFound() {
  return (
    <section>
      <PageHeader title="Сторінку не знайдено" />
      <Link to="/">На головну сторінку</Link>
    </section>
  )
}

export function Home() {
  const user = useUser()
  return <Navigate to={homeFor(user.role)} replace />
}
