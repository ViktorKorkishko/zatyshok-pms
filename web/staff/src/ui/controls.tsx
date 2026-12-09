import { useId, type ReactNode } from 'react'
import { errorMessage } from '../api/errors'

interface FieldProps {
  label: string
  error?: string
  hint?: string
  /** Renders the control with the id that links it to the label and the error. */
  children: (props: { id: string; 'aria-invalid'?: true; 'aria-describedby'?: string }) => ReactNode
  wide?: boolean
}

/** A form field: label, control, error of the API for this field or a hint. */
export function Field({ label, error, hint, children, wide }: FieldProps) {
  const id = useId()
  const messageId = `${id}-message`
  return (
    <div className={wide ? 'field field-wide' : 'field'}>
      <label htmlFor={id}>{label}</label>
      {children({
        id,
        'aria-invalid': error ? true : undefined,
        'aria-describedby': error || hint ? messageId : undefined,
      })}
      {error ? (
        <p id={messageId} className="field-error">
          {error}
        </p>
      ) : hint ? (
        <p id={messageId} className="field-hint">
          {hint}
        </p>
      ) : null}
    </div>
  )
}

/** The error of a request in a red box; errors by field are shown next to the fields themselves. */
export function ErrorAlert({ error }: { error: unknown }) {
  if (!error) {
    return null
  }

  return (
    <div className="alert alert-error" role="alert">
      {errorMessage(error)}
    </div>
  )
}

export function Notice({ children, tone = 'info' }: { children: ReactNode; tone?: 'info' | 'warning' }) {
  return <div className={`alert alert-${tone}`}>{children}</div>
}

export function Loading({ label = 'Завантаження…' }: { label?: string }) {
  return (
    <p className="loading" role="status">
      {label}
    </p>
  )
}

export function Empty({ children }: { children: ReactNode }) {
  return <p className="empty">{children}</p>
}

export type Tone = 'neutral' | 'info' | 'success' | 'warning' | 'danger' | 'muted'

export function Badge({ tone, children }: { tone: Tone; children: ReactNode }) {
  return <span className={`badge badge-${tone}`}>{children}</span>
}

interface PagerProps {
  page: number
  totalPages: number
  totalCount: number
  onPage: (page: number) => void
}

export function Pager({ page, totalPages, totalCount, onPage }: PagerProps) {
  if (totalPages <= 1) {
    return <p className="pager-total">Усього: {totalCount}</p>
  }

  return (
    <nav className="pager" aria-label="Сторінки">
      <button type="button" className="btn" disabled={page <= 1} onClick={() => onPage(page - 1)}>
        ← Попередня
      </button>
      <span>
        Сторінка {page} з {totalPages} · усього {totalCount}
      </span>
      <button type="button" className="btn" disabled={page >= totalPages} onClick={() => onPage(page + 1)}>
        Наступна →
      </button>
    </nav>
  )
}

export function PageHeader({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <header className="page-header">
      <h1>{title}</h1>
      {children ? <div className="page-actions">{children}</div> : null}
    </header>
  )
}
