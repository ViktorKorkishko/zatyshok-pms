import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { api, unwrap } from '../../api/client'
import type { MaintenanceIssue } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { formatDateTime } from '../../format'
import { Empty, ErrorAlert, Loading, PageHeader, Pager } from '../../ui/controls'
import { ReportIssueDialog, ResolveIssueDialog } from './IssueDialogs'

/**
 * Faults of the rooms of the hotel (FR-30, UC-16): the open ones are the list for the maintenance service; the head
 * housekeeper or the manager returns a room to service once it is repaired.
 */
export function MaintenancePage() {
  const user = useUser()
  const [params, setParams] = useSearchParams()
  const resolved = params.get('resolved') === '1'
  const page = Number(params.get('page') ?? 1)
  const [reporting, setReporting] = useState(false)
  const [resolving, setResolving] = useState<MaintenanceIssue | null>(null)

  const issues = useQuery({
    queryKey: ['issues', 'list', { resolved, page }],
    queryFn: () =>
      unwrap(api.GET('/api/v1/maintenance-issues', { params: { query: { isOpen: !resolved, page, pageSize: 25 } } })),
    placeholderData: keepPreviousData,
  })

  function show(next: { resolved?: boolean; page?: number }) {
    const query = new URLSearchParams()
    if (next.resolved ?? resolved) {
      query.set('resolved', '1')
    }

    if (next.page && next.page > 1) {
      query.set('page', String(next.page))
    }

    setParams(query, { replace: true })
  }

  const canResolve = allows(user.role, 'resolveIssues')
  return (
    <section>
      <PageHeader title="Несправності">
        {allows(user.role, 'reportIssues') ? (
          <button type="button" className="btn btn-primary" onClick={() => setReporting(true)}>
            Повідомити про несправність
          </button>
        ) : null}
      </PageHeader>
      <div className="tabs" role="tablist" aria-label="Несправності">
        <button type="button" role="tab" className="tab" aria-selected={!resolved} onClick={() => show({ resolved: false })}>
          Відкриті
        </button>
        <button type="button" role="tab" className="tab" aria-selected={resolved} onClick={() => show({ resolved: true })}>
          Усунені
        </button>
      </div>
      {issues.isPending ? <Loading /> : null}
      <ErrorAlert error={issues.error} />
      {issues.data && issues.data.items.length === 0 ? (
        <Empty>{resolved ? 'Усунених несправностей ще немає.' : 'Усі номери справні.'}</Empty>
      ) : null}
      {issues.data && issues.data.items.length > 0 ? (
        <>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Номер</th>
                  <th>Несправність</th>
                  <th>Виявив(-ла)</th>
                  <th>Коли</th>
                  {resolved ? (
                    <>
                      <th>Що зроблено</th>
                      <th>Усунено</th>
                    </>
                  ) : canResolve ? (
                    <th aria-label="Дія" />
                  ) : null}
                </tr>
              </thead>
              <tbody>
                {issues.data.items.map((issue) => (
                  <tr key={issue.id}>
                    <td>
                      <strong>{issue.roomNumber}</strong>
                    </td>
                    <td>
                      {issue.description}
                      {issue.housekeepingTaskId ? <div className="muted small">виявлено під час прибирання</div> : null}
                    </td>
                    <td>{issue.reportedByName ?? '—'}</td>
                    <td className="nowrap">{formatDateTime(issue.reportedAtUtc)}</td>
                    {resolved ? (
                      <>
                        <td>{issue.resolutionNote ?? '—'}</td>
                        <td>
                          <span className="nowrap">{formatDateTime(issue.resolvedAtUtc)}</span>
                          <div className="muted small">{issue.resolvedByName}</div>
                        </td>
                      </>
                    ) : canResolve ? (
                      <td className="actions-cell">
                        <button type="button" className="btn btn-small" onClick={() => setResolving(issue)}>
                          Повернути в експлуатацію
                        </button>
                      </td>
                    ) : null}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager
            page={issues.data.page}
            totalPages={issues.data.totalPages}
            totalCount={issues.data.totalCount}
            onPage={(next) => show({ page: next })}
          />
        </>
      ) : null}
      {reporting ? <ReportIssueDialog onClose={() => setReporting(false)} /> : null}
      {resolving ? <ResolveIssueDialog issue={resolving} onClose={() => setResolving(null)} /> : null}
    </section>
  )
}
