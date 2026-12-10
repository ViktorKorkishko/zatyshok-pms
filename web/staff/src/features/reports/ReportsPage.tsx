import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { api, unwrap } from '../../api/client'
import { fieldError } from '../../api/errors'
import type { OccupancyReport, ReportGrouping, RevenueReport } from '../../api/types'
import { allows } from '../../auth/roles'
import { useUser } from '../../auth/session'
import { addDays, formatDate, formatMoney, formatPercent, todayIso } from '../../format'
import { ErrorAlert, Field, Loading, PageHeader } from '../../ui/controls'
import { HotelSelect } from '../../ui/HotelSelect'
import { ColumnChart } from './ColumnChart'

const count = new Intl.NumberFormat('uk-UA')
const compact = new Intl.NumberFormat('uk-UA', { notation: 'compact', maximumFractionDigits: 1 })
const monthShort = new Intl.DateTimeFormat('uk-UA', { month: 'short', timeZone: 'UTC' })
const monthLong = new Intl.DateTimeFormat('uk-UA', { month: 'long', year: 'numeric', timeZone: 'UTC' })

const plain = (value: number) => count.format(value).replace(/[\u00a0\u202f]/g, ' ')
const money = (value: number) => formatMoney(value)
const whole = new Intl.NumberFormat('uk-UA', { maximumFractionDigits: 0 })
/** A figure of a tile: whole hryvnias, millions compact (12 900 грн, 1,2 млн грн). */
const moneyFigure = (value: number) =>
  `${(Math.abs(value) >= 1_000_000 ? compact.format(value) : whole.format(value)).replace(/[\u00a0\u202f]/g, ' ')} грн`
/** Axis of money: in full under 10 000, compact on an axis that reaches it (one style per axis). */
const moneyAxis = (value: number, top: number) =>
  (top >= 10_000 ? compact.format(value) : plain(value)).replace(/[\u00a0\u202f]/g, ' ')

interface Period {
  start: string
  end: string
}

/** The column of a day or of a month; a month cut by the period says which of its days it holds. */
function periodLabels(periods: Period[], groupBy: ReportGrouping) {
  return {
    ticks: periods.map((p) => (groupBy === 'Day' ? formatDate(p.start).slice(0, 5) : monthShort.format(new Date(p.start)))),
    labels: periods.map((p) => {
      if (groupBy === 'Day') {
        return formatDate(p.start)
      }

      const month = monthLong.format(new Date(p.start))
      const whole = p.start.endsWith('-01') && addDays(p.end, 1).endsWith('-01')
      return whole ? month : `${month}, ${formatDate(p.start).slice(0, 5)}–${formatDate(p.end).slice(0, 5)}`
    }),
  }
}

interface Preset {
  label: string
  range: (today: string) => { from: string; to: string; group: ReportGrouping }
}

const presets: Preset[] = [
  { label: 'Цей місяць', range: (today) => ({ from: `${today.slice(0, 8)}01`, to: today, group: 'Day' }) },
  {
    label: 'Минулий місяць',
    range: (today) => {
      const end = addDays(`${today.slice(0, 8)}01`, -1)
      return { from: `${end.slice(0, 8)}01`, to: end, group: 'Day' }
    },
  },
  { label: '30 днів', range: (today) => ({ from: addDays(today, -29), to: today, group: 'Day' }) },
  { label: 'Цей рік', range: (today) => ({ from: `${today.slice(0, 4)}-01-01`, to: today, group: 'Month' }) },
]

function Tile({ label, value, hero }: { label: string; value: string; hero?: boolean }) {
  return (
    <div className={hero ? 'tile tile-hero' : 'tile'}>
      <div className="tile-label">{label}</div>
      <div className="tile-value">{value}</div>
    </div>
  )
}

/** Name, bar and figure of every hotel on one scale (a meter list): the hotels of the network side by side. */
interface HotelBarsProps {
  caption: string
  figure: string
  rows: { name: string; share: number; figure: string; extra: string }[]
}

function HotelBars({ rows, caption, figure }: HotelBarsProps) {
  return (
    <div className="table-wrap">
      <table>
        <caption className="visually-hidden">{caption}</caption>
        <thead>
          <tr>
            <th>Готель</th>
            <th aria-label="Порівняння" />
            <th className="num">{figure}</th>
            <th className="num">Номеро-ночі, зайняті / доступні</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={row.name}>
              <td>{row.name}</td>
              <td className="meter-cell">
                <div className="meter-track" aria-hidden="true">
                  <div className="meter-fill" style={{ width: `${Math.min(100, row.share * 100)}%` }} />
                </div>
              </td>
              <td className="num nowrap">{row.figure}</td>
              <td className="num nowrap">{row.extra}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function ViewToggle({ table, onChange }: { table: boolean; onChange: (table: boolean) => void }) {
  return (
    <div className="chips" role="group" aria-label="Вигляд">
      <button type="button" className="chip" aria-pressed={!table} onClick={() => onChange(false)}>
        Графік
      </button>
      <button type="button" className="chip" aria-pressed={table} onClick={() => onChange(true)}>
        Таблиця
      </button>
    </div>
  )
}

function OccupancyView({ report }: { report: OccupancyReport }) {
  const [table, setTable] = useState(false)
  const { labels, ticks } = periodLabels(report.periods, report.groupBy)
  const nights = (f: OccupancyReport['total']) => `${plain(f.occupiedRoomNights)} / ${plain(f.availableRoomNights)}`
  return (
    <>
      <div className="tiles">
        <Tile hero label="Завантаження" value={formatPercent(report.total.occupancyPct)} />
        <Tile label="Зайняті номеро-ночі" value={plain(report.total.occupiedRoomNights)} />
        <Tile label="Доступні номеро-ночі" value={plain(report.total.availableRoomNights)} />
      </div>
      <div className="section">
        <div className="section-head">
          <h2>Завантаження {report.groupBy === 'Day' ? 'по днях' : 'по місяцях'}, %</h2>
          <ViewToggle table={table} onChange={setTable} />
        </div>
        {table ? (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>{report.groupBy === 'Day' ? 'День' : 'Місяць'}</th>
                  <th className="num">Завантаження</th>
                  <th className="num">Зайняті номеро-ночі</th>
                  <th className="num">Доступні номеро-ночі</th>
                </tr>
              </thead>
              <tbody>
                {report.periods.map((p, i) => (
                  <tr key={p.start}>
                    <td>{labels[i]}</td>
                    <td className="num">{formatPercent(p.figures.occupancyPct)}</td>
                    <td className="num">{plain(p.figures.occupiedRoomNights)}</td>
                    <td className="num">{plain(p.figures.availableRoomNights)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <ColumnChart
            title="Завантаження, %"
            labels={labels}
            ticks={ticks}
            series={[{ name: 'Завантаження', color: 'var(--series-1)', values: report.periods.map((p) => p.figures.occupancyPct ?? 0) }]}
            max={100}
            format={(value) => formatPercent(value)}
            formatAxis={(value) => `${value} %`}
            details={(i) => `${nights(report.periods[i].figures)} номеро-ночей`}
          />
        )}
      </div>
      {report.hotels.length > 1 ? (
        <div className="section">
          <h2>Готелі мережі</h2>
          <HotelBars
            caption="Завантаження готелів за період"
            figure="Завантаження"
            rows={report.hotels.map((h) => ({
              name: h.hotelName,
              share: (h.figures.occupancyPct ?? 0) / 100,
              figure: formatPercent(h.figures.occupancyPct),
              extra: nights(h.figures),
            }))}
          />
        </div>
      ) : null}
    </>
  )
}

function RevenueView({ report }: { report: RevenueReport }) {
  const [table, setTable] = useState(false)
  const { labels, ticks } = periodLabels(report.periods, report.groupBy)
  const ranked = [...report.hotels].sort((a, b) => b.figures.totalRevenue - a.figures.totalRevenue)
  const highest = Math.max(1, ...ranked.map((h) => h.figures.totalRevenue))
  return (
    <>
      <div className="tiles">
        <Tile hero label="Дохід разом" value={moneyFigure(report.total.totalRevenue)} />
        <Tile label="Проживання" value={moneyFigure(report.total.roomRevenue)} />
        <Tile label="Послуги" value={moneyFigure(report.total.serviceRevenue)} />
        <Tile label="Середній тариф (ADR)" value={report.total.averageDailyRate === null ? '—' : moneyFigure(report.total.averageDailyRate)} />
        <Tile label="Дохід на номер (RevPAR)" value={report.total.revPar === null ? '—' : moneyFigure(report.total.revPar)} />
      </div>
      <div className="section">
        <div className="section-head">
          <h2>Дохід {report.groupBy === 'Day' ? 'по днях' : 'по місяцях'}, грн</h2>
          <ViewToggle table={table} onChange={setTable} />
        </div>
        {table ? (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>{report.groupBy === 'Day' ? 'День' : 'Місяць'}</th>
                  <th className="num">Проживання</th>
                  <th className="num">Послуги</th>
                  <th className="num">Разом</th>
                  <th className="num">ADR</th>
                  <th className="num">RevPAR</th>
                </tr>
              </thead>
              <tbody>
                {report.periods.map((p, i) => (
                  <tr key={p.start}>
                    <td>{labels[i]}</td>
                    <td className="num">{money(p.figures.roomRevenue)}</td>
                    <td className="num">{money(p.figures.serviceRevenue)}</td>
                    <td className="num">{money(p.figures.totalRevenue)}</td>
                    <td className="num">{formatMoney(p.figures.averageDailyRate)}</td>
                    <td className="num">{formatMoney(p.figures.revPar)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <ColumnChart
            title="Дохід, грн"
            labels={labels}
            ticks={ticks}
            series={[
              { name: 'Проживання', color: 'var(--series-1)', values: report.periods.map((p) => p.figures.roomRevenue) },
              { name: 'Послуги', color: 'var(--series-2)', values: report.periods.map((p) => p.figures.serviceRevenue) },
            ]}
            format={money}
            formatAxis={moneyAxis}
          />
        )}
      </div>
      {report.hotels.length > 1 ? (
        <div className="section">
          <h2>Готелі мережі за доходом</h2>
          <HotelBars
            caption="Дохід готелів за період, від більшого"
            figure="Дохід"
            rows={ranked.map((h) => ({
              name: h.hotelName,
              share: h.figures.totalRevenue / highest,
              figure: money(h.figures.totalRevenue),
              extra: `${plain(h.figures.occupiedRoomNights)} / ${plain(h.figures.availableRoomNights)}`,
            }))}
          />
        </div>
      ) : null}
    </>
  )
}

/**
 * Occupancy and revenue of a hotel or of the network (FR-35, FR-36): by days or months of a period, with the
 * hotels side by side for the management of the network. The filters above scope everything below them.
 */
export function ReportsPage() {
  const user = useUser()
  const [params, setParams] = useSearchParams()
  const today = todayIso()
  const preset = presets[0].range(today)
  const from = params.get('from') ?? preset.from
  const to = params.get('to') ?? preset.to
  const groupBy = (params.get('group') ?? preset.group) as ReportGrouping
  const hotelId = user.hotelId ? undefined : params.get('hotel') || undefined
  const canRevenue = allows(user.role, 'viewRevenue')
  const tab = canRevenue && params.get('tab') === 'revenue' ? 'revenue' : 'occupancy'

  function update(changes: Record<string, string>) {
    const next = new URLSearchParams(params)
    Object.entries(changes).forEach(([key, value]) => (value ? next.set(key, value) : next.delete(key)))
    setParams(next, { replace: true })
  }

  const query = { from, to, groupBy, hotelId }
  const occupancy = useQuery({
    queryKey: ['reports', 'occupancy', query],
    queryFn: () => unwrap(api.GET('/api/v1/reports/occupancy', { params: { query } })),
    enabled: tab === 'occupancy',
    placeholderData: keepPreviousData,
  })
  const revenue = useQuery({
    queryKey: ['reports', 'revenue', query],
    queryFn: () => unwrap(api.GET('/api/v1/reports/revenue', { params: { query } })),
    enabled: tab === 'revenue',
    placeholderData: keepPreviousData,
  })

  const current = tab === 'revenue' ? revenue : occupancy
  const error = current.error
  const fromError = fieldError(error, 'from')
  const toError = fieldError(error, 'to')
  return (
    <section className="report">
      <PageHeader title="Звіти" />
      {canRevenue ? (
        <div className="tabs" role="tablist" aria-label="Звіт">
          <button type="button" role="tab" className="tab" aria-selected={tab === 'occupancy'} onClick={() => update({ tab: '' })}>
            Завантаження
          </button>
          <button type="button" role="tab" className="tab" aria-selected={tab === 'revenue'} onClick={() => update({ tab: 'revenue' })}>
            Дохід
          </button>
        </div>
      ) : null}
      <div className="filters">
        <div className="chips preset-chips" role="group" aria-label="Період">
          {presets.map((p) => {
            const range = p.range(today)
            const selected = range.from === from && range.to === to && range.group === groupBy
            return (
              <button
                key={p.label}
                type="button"
                className="chip"
                aria-pressed={selected}
                onClick={() => update({ from: range.from, to: range.to, group: range.group })}
              >
                {p.label}
              </button>
            )
          })}
        </div>
        <Field label="З ночі" error={fromError}>
          {(props) => <input {...props} type="date" value={from} onChange={(event) => update({ from: event.target.value })} />}
        </Field>
        <Field label="По ніч" error={toError}>
          {(props) => <input {...props} type="date" value={to} onChange={(event) => update({ to: event.target.value })} />}
        </Field>
        <Field label="Розбивка">
          {(props) => (
            <select {...props} value={groupBy} onChange={(event) => update({ group: event.target.value })}>
              <option value="Day">По днях</option>
              <option value="Month">По місяцях</option>
            </select>
          )}
        </Field>
        {user.hotelId ? null : (
          <Field label="Готель">
            {(props) => (
              <HotelSelect {...props} value={hotelId ?? ''} onChange={(hotel) => update({ hotel })} allLabel="Уся мережа" />
            )}
          </Field>
        )}
      </div>
      <ErrorAlert error={fromError || toError ? null : error} />
      {current.isPending && current.fetchStatus !== 'idle' ? <Loading /> : null}
      <div className={current.isPlaceholderData ? 'report-body is-stale' : 'report-body'}>
        {tab === 'occupancy' && occupancy.data ? <OccupancyView report={occupancy.data} /> : null}
        {tab === 'revenue' && revenue.data ? <RevenueView report={revenue.data} /> : null}
      </div>
    </section>
  )
}
