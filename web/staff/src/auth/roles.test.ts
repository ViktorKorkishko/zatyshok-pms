import { describe, expect, it } from 'vitest'
import { allows, homeFor, menuFor } from './roles'

describe('menu by role', () => {
  it('starts the receptionist at the front desk and hides staff accounts', () => {
    expect(homeFor('Receptionist')).toBe('/front-desk')
    expect(menuFor('Receptionist').map((item) => item.to)).toEqual([
      '/front-desk',
      '/bookings',
      '/guests',
      '/rooms',
      '/invoices',
    ])
  })

  it('gives the housekeeper her tasks, rooms and faults only', () => {
    expect(menuFor('Housekeeper').map((item) => item.to)).toEqual(['/my-tasks', '/rooms', '/maintenance'])
  })

  it('starts the administrator with the users, as UC-02 asks', () => {
    expect(homeFor('Administrator')).toBe('/staff')
    expect(menuFor('Administrator').map((item) => item.to)).toEqual(['/staff', '/rooms', '/audit'])
  })

  it('gives the network executive the reports only', () => {
    expect(homeFor('Executive')).toBe('/reports')
    expect(menuFor('Executive')).toHaveLength(1)
  })

  it('lets only the hotel manager confirm a check-out with a debt', () => {
    expect(allows('HotelManager', 'confirmDebt')).toBe(true)
    expect(allows('Receptionist', 'confirmDebt')).toBe(false)
    expect(allows(undefined, 'confirmDebt')).toBe(false)
  })

  it('has no page for a guest', () => {
    expect(homeFor('Guest')).toBe('/no-access')
  })
})
