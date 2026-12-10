import { useMutation, useQuery } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import { useRefresh } from '../../api/invalidate'
import type { DocumentType } from '../../api/types'
import { documentTypeNames } from '../../format'
import { ErrorAlert, Field, Loading } from '../../ui/controls'

/**
 * The document of a guest, asked for at the check-in when the profile has none (FR-23, UC-12 A3). The API changes
 * the whole profile, so the form sends the other fields as they are.
 */
export function GuestDocumentForm({ guestId, onSaved }: { guestId: string; onSaved: () => void }) {
  const refresh = useRefresh()
  const guest = useQuery({
    queryKey: ['guests', guestId],
    queryFn: () => unwrap(api.GET('/api/v1/guests/{id}', { params: { path: { id: guestId } } })),
  })

  const save = useMutation({
    mutationFn: (document: { documentType: DocumentType; documentNumber: string }) => {
      const current = guest.data!
      return unwrap(
        api.PUT('/api/v1/guests/{id}', {
          params: { path: { id: guestId } },
          body: {
            lastName: current.lastName,
            firstName: current.firstName,
            middleName: current.middleName,
            birthDate: current.birthDate,
            citizenship: current.citizenship,
            phone: current.phone,
            email: current.email,
            preferences: current.preferences,
            staffNotes: current.staffNotes,
            ...document,
          },
        }),
      )
    },
    onSuccess: async () => {
      await refresh('guests', 'front-desk')
      onSaved()
    },
  })

  if (guest.isPending) {
    return <Loading />
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    save.mutate({
      documentType: form.get('documentType') as DocumentType,
      documentNumber: String(form.get('documentNumber') ?? '').trim(),
    })
  }

  return (
    <form className="card form-grid" onSubmit={submit} aria-label="Документ гостя">
      <div className="field-wide">
        <strong>{guest.data?.fullName}</strong>: у профілі немає документа, без нього заселити не можна.
      </div>
      <ErrorAlert error={fieldError(save.error, 'documentNumber') ? null : save.error} />
      <Field label="Тип документа">
        {(props) => (
          <select {...props} name="documentType" defaultValue={guest.data?.documentType ?? 'Passport'}>
            {Object.entries(documentTypeNames).map(([value, name]) => (
              <option key={value} value={value}>
                {name}
              </option>
            ))}
          </select>
        )}
      </Field>
      <Field label="Серія і номер" error={fieldError(save.error, 'documentNumber')}>
        {(props) => <input {...props} name="documentNumber" required data-autofocus />}
      </Field>
      <div className="form-actions field-wide">
        <button type="submit" className="btn" disabled={save.isPending}>
          Зберегти документ
        </button>
      </div>
    </form>
  )
}
