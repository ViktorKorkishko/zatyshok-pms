import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { OccupancyReport, RevenueReport } from '../../api/types'
import { todayIso } from '../../format'
import { hotels, kyivId, mockApi, renderApp, signIn } from '../../test/api'
import { niceScale } from './scale'

const figures = (occupied: number, available: number) => ({
  availableRoomNights: available,
  occupiedRoomNights: occupied,
  occupancyPct: available ? Math.round((occupied / available) * 10000) / 100 : null,
})

const occupancy: OccupancyReport = {
  from: '2027-03-01',
  to: '2027-03-02',
  hotelId: null,
  groupBy: 'Day',
  periods: [
    { start: '2027-03-01', end: '2027-03-01', figures: figures(15, 20) },
    { start: '2027-03-02', end: '2027-03-02', figures: figures(5, 20) },
  ],
  hotels: [
    { hotelId: kyivId, hotelName: 'Затишок Київ', figures: figures(16, 20) },
    { hotelId: 'h-2', hotelName: 'Затишок Львів', figures: figures(4, 20) },
  ],
  total: figures(20, 40),
}

const money = (room: number, service: number, occupied: number, available: number) => ({
  roomRevenue: room,
  serviceRevenue: service,
  totalRevenue: room + service,
  availableRoomNights: available,
  occupiedRoomNights: occupied,
  averageDailyRate: occupied ? room / occupied : null,
  revPar: available ? room / available : null,
})

const revenue: RevenueReport = {
  ...occupancy,
  periods: [
    { start: '2027-03-01', end: '2027-03-01', figures: money(36000, 1500, 15, 20) },
    { start: '2027-03-02', end: '2027-03-02', figures: money(12000, 0, 5, 20) },
  ],
  hotels: [
    { hotelId: kyivId, hotelName: 'Затишок Київ', figures: money(38400, 1500, 16, 20) },
    { hotelId: 'h-2', hotelName: 'Затишок Львів', figures: money(9600, 0, 4, 20) },
  ],
  total: money(48000, 1500, 20, 40),
}

describe('niceScale', () => {
  it('rounds the top of the axis up to a step of 1, 2, 2.5 or 5', () => {
    expect(niceScale(12900)).toEqual({ top: 15000, step: 5000 })
    expect(niceScale(37)).toEqual({ top: 40, step: 10 })
    expect(niceScale(0)).toEqual({ top: 4, step: 1 })
  })
})

describe('ReportsPage', () => {
  it('shows the occupancy of the network for this month with the hotels side by side and a table view', async () => {
    signIn({ role: 'Executive', hotelId: null })
    const fake = mockApi({ 'GET /api/v1/hotels': hotels, 'GET /api/v1/reports/occupancy': occupancy })
    renderApp('/')

    expect(await screen.findByText('50 %', { selector: '.tile-value' })).toBeInTheDocument()
    const today = todayIso()
    const query = fake.called('GET', '/api/v1/reports/occupancy')[0].query
    expect([query.get('from'), query.get('to'), query.get('groupBy'), query.get('hotelId')]).toEqual([
      `${today.slice(0, 8)}01`,
      today,
      'Day',
      null,
    ])
    expect(screen.getByRole('button', { name: 'Цей місяць' })).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByRole('row', { name: /Затишок Київ.*80 %.*16 \/ 20/ })).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Таблиця' }))
    expect(screen.getByRole('row', { name: /01\.03\.2027.*75 %.*15.*20/ })).toBeInTheDocument()
  })

  it('reads the columns of the chart from the keyboard', async () => {
    signIn({ role: 'HotelManager' })
    mockApi({ 'GET /api/v1/hotels': hotels, 'GET /api/v1/reports/occupancy': { ...occupancy, hotelId: kyivId, hotels: occupancy.hotels.slice(0, 1) } })
    renderApp('/reports')

    const chart = await screen.findByRole('group', { name: /Завантаження, %/ })
    chart.focus()
    expect(await within(chart).findByRole('status')).toHaveTextContent('75 %15 / 20 номеро-ночей01.03.2027')
    await userEvent.keyboard('{ArrowRight}')
    expect(within(chart).getByRole('status')).toHaveTextContent('25 %5 / 20 номеро-ночей02.03.2027')
    // One hotel: no comparison of the hotels.
    expect(screen.queryByText('Готелі мережі')).not.toBeInTheDocument()
  })

  it('splits the revenue into stay and services and ranks the hotels by it', async () => {
    signIn({ role: 'Accountant', hotelId: null })
    const fake = mockApi({
      'GET /api/v1/hotels': hotels,
      'GET /api/v1/reports/occupancy': occupancy,
      'GET /api/v1/reports/revenue': revenue,
    })
    renderApp('/reports')

    await userEvent.click(await screen.findByRole('tab', { name: 'Дохід' }))
    expect(await screen.findByText('49 500 грн')).toBeInTheDocument()
    expect(screen.getByText('2 400 грн')).toBeInTheDocument() // ADR = 48 000 / 20
    const rows = within(screen.getByRole('table', { name: 'Дохід готелів за період, від більшого' })).getAllByRole('row')
    expect(rows[1]).toHaveTextContent('Затишок Київ')
    expect(screen.getByText('Проживання', { selector: '.legend li' })).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Цей рік' }))
    const last = fake.called('GET', '/api/v1/reports/revenue').at(-1)!.query
    expect([last.get('from'), last.get('groupBy')]).toEqual([`${todayIso().slice(0, 4)}-01-01`, 'Month'])
  })

  it('gives the reservation agent the occupancy only', async () => {
    signIn({ role: 'ReservationAgent', hotelId: null })
    mockApi({ 'GET /api/v1/hotels': hotels, 'GET /api/v1/reports/occupancy': occupancy })
    renderApp('/reports?tab=revenue')

    expect(await screen.findByText('Зайняті номеро-ночі')).toBeInTheDocument()
    expect(screen.queryByRole('tab', { name: 'Дохід' })).not.toBeInTheDocument()
  })
})
