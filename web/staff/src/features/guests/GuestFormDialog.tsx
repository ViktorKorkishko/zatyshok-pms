import { useMutation } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import type { DocumentType, Guest, GuestRequest } from '../../api/types'
import { documentTypeNames } from '../../format'
import { ErrorAlert, Field } from '../../ui/controls'
import { Dialog } from '../../ui/Dialog'
import { useToast } from '../../ui/toasts'

const fields: { name: keyof GuestRequest; label: string; type?: string; wide?: boolean; max?: number }[] = [
  { name: 'lastName', label: 'Прізвище', max: 100 },
  { name: 'firstName', label: "Ім'я", max: 100 },
  { name: 'middleName', label: 'По батькові', max: 100 },
  { name: 'birthDate', label: 'Дата народження', type: 'date' },
  { name: 'phone', label: 'Телефон', type: 'tel', max: 32 },
  { name: 'email', label: 'Електронна пошта', type: 'email', max: 256 },
  { name: 'citizenship', label: 'Громадянство', max: 100 },
]

interface GuestFormDialogProps {
  /** The guest to change; without it a new profile is created (FR-23). */
  guest?: Guest
  onClose: () => void
  onSaved?: (guest: Guest) => void
}

/** The profile of a guest: name, contacts, document, preferences and notes of the staff (FR-23). */
export function GuestFormDialog({ guest, onClose, onSaved }: GuestFormDialogProps) {
  const refresh = useRefresh()
  const toast = useToast()
  const save = useMutation({
    mutationFn: (body: GuestRequest) =>
      guest
        ? unwrap(api.PUT('/api/v1/guests/{id}', { params: { path: { id: guest.id } }, body }))
        : unwrap(api.POST('/api/v1/guests', { body })),
    onSuccess: async (result) => {
      await refresh('guests', 'front-desk')
      toast(guest ? `Профіль ${result.fullName} збережено.` : `Гостя ${result.fullName} додано.`)
      onSaved?.(result)
      onClose()
    },
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const text = (name: string) => {
      const value = String(form.get(name) ?? '').trim()
      return value === '' ? null : value
    }

    const documentType = text('documentType') as DocumentType | null
    save.mutate({
      lastName: text('lastName') ?? '',
      firstName: text('firstName') ?? '',
      middleName: text('middleName'),
      birthDate: text('birthDate'),
      citizenship: text('citizenship'),
      phone: text('phone'),
      email: text('email'),
      documentType,
      documentNumber: text('documentNumber'),
      preferences: text('preferences'),
      staffNotes: text('staffNotes'),
    })
  }

  const error = (name: string) => fieldError(save.error, name)
  const named = [...fields.map((f) => f.name), 'documentType', 'documentNumber', 'preferences', 'staffNotes']
  return (
    <Dialog title={guest ? `Гість: ${guest.fullName}` : 'Новий гість'} onClose={onClose} wide>
      <form className="form-grid" onSubmit={submit} noValidate>
        <div className="field-wide">
          <ErrorAlert error={named.some((name) => error(name)) ? null : save.error} />
        </div>
        {fields.map((field) => (
          <Field key={field.name} label={field.label} error={error(field.name)}>
            {(props) => (
              <input
                {...props}
                name={field.name}
                type={field.type ?? 'text'}
                maxLength={field.max}
                defaultValue={(guest?.[field.name as keyof Guest] as string | null | undefined) ?? ''}
              />
            )}
          </Field>
        ))}
        <Field label="Документ" error={error('documentType')}>
          {(props) => (
            <select {...props} name="documentType" defaultValue={guest?.documentType ?? ''}>
              <option value="">Немає</option>
              {Object.entries(documentTypeNames).map(([value, name]) => (
                <option key={value} value={value}>
                  {name}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Серія і номер документа" error={error('documentNumber')}>
          {(props) => <input {...props} name="documentNumber" maxLength={32} defaultValue={guest?.documentNumber ?? ''} />}
        </Field>
        <Field label="Вподобання гостя" error={error('preferences')} wide>
          {(props) => <textarea {...props} name="preferences" maxLength={1000} defaultValue={guest?.preferences ?? ''} />}
        </Field>
        <Field label="Примітки персоналу" error={error('staffNotes')} wide hint="Гість їх не бачить.">
          {(props) => <textarea {...props} name="staffNotes" maxLength={1000} defaultValue={guest?.staffNotes ?? ''} />}
        </Field>
        <div className="form-actions field-wide">
          <button type="button" className="btn" onClick={onClose}>
            Скасувати
          </button>
          <button type="submit" className="btn btn-primary" disabled={save.isPending}>
            {guest ? 'Зберегти' : 'Додати гостя'}
          </button>
        </div>
      </form>
    </Dialog>
  )
}
