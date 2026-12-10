import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, unwrap } from '../../api/client'
import type { Guest } from '../../api/types'
import { Badge, Empty, ErrorAlert, Loading, PageHeader, Pager } from '../../ui/controls'
import { GuestFormDialog } from './GuestFormDialog'
import { guestQuery } from './guestQuery'

/** Guests of the network (FR-23): search, a new profile, changes of a profile. */
export function GuestsPage() {
  const [text, setText] = useState('')
  const [page, setPage] = useState(1)
  const [editing, setEditing] = useState<Guest | 'new' | null>(null)

  const guests = useQuery({
    queryKey: ['guests', 'list', text, page],
    queryFn: () => unwrap(api.GET('/api/v1/guests', { params: { query: { ...guestQuery(text), page, pageSize: 25 } } })),
    placeholderData: keepPreviousData,
  })

  function search(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setText(String(new FormData(event.currentTarget).get('q') ?? ''))
    setPage(1)
  }

  return (
    <section>
      <PageHeader title="Гості">
        <button type="button" className="btn btn-primary" onClick={() => setEditing('new')}>
          Новий гість
        </button>
      </PageHeader>
      <div className="filters">
        <form onSubmit={search} className="field field-search" role="search">
          <label htmlFor="guest-search">Прізвище, телефон або пошта</label>
          <input id="guest-search" name="q" type="search" data-search placeholder="Enter — шукати" />
        </form>
      </div>
      {guests.isPending ? <Loading /> : null}
      <ErrorAlert error={guests.error} />
      {guests.data && guests.data.items.length === 0 ? <Empty>Гостей не знайдено.</Empty> : null}
      {guests.data && guests.data.items.length > 0 ? (
        <>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Гість</th>
                  <th>Телефон</th>
                  <th>Пошта</th>
                  <th>Документ</th>
                  <th>Портал</th>
                </tr>
              </thead>
              <tbody>
                {guests.data.items.map((guest) => (
                  <tr key={guest.id} className="row-link" onClick={() => setEditing(guest)}>
                    <td>
                      <button type="button" className="link-button" onClick={() => setEditing(guest)}>
                        {guest.fullName}
                      </button>
                    </td>
                    <td>{guest.phone ?? '—'}</td>
                    <td>{guest.email ?? '—'}</td>
                    <td>{guest.hasDocument ? <Badge tone="success">є</Badge> : <Badge tone="warning">немає</Badge>}</td>
                    <td>{guest.hasAccount ? 'обліковий запис' : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager page={guests.data.page} totalPages={guests.data.totalPages} totalCount={guests.data.totalCount} onPage={setPage} />
        </>
      ) : null}
      {editing ? (
        <GuestFormDialog guest={editing === 'new' ? undefined : editing} onClose={() => setEditing(null)} />
      ) : null}
    </section>
  )
}
