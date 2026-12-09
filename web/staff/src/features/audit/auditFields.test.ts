import { describe, expect, it } from 'vitest'
import { auditFieldName, auditValue } from './auditFields'

describe('the changes of the audit log', () => {
  it('names the fields and their values in the words of the workplace', () => {
    expect(auditFieldName('Room', 'Status')).toBe('Стан')
    expect(auditValue('Room', 'Status', 'OutOfOrder')).toBe('На ремонті')
    expect(auditValue('Booking', 'Status', 'CheckedIn')).toBe('Гість проживає')
    expect(auditValue('User', 'Status', 'Blocked')).toBe('Заблокований')
    expect(auditFieldName('User', 'MustChangePassword')).toBe('Треба змінити тимчасовий пароль')
    expect(auditValue('User', 'MustChangePassword', false)).toBe('ні')
    expect(auditValue('HousekeepingTask', 'Type', 'AfterDeparture')).toBe('Після виїзду')
    expect(auditValue('HousekeepingTask', 'Priority', 1)).toBe('Високий')
    expect(auditValue('Payment', 'Method', 'BankTransfer')).toBe('Банківський переказ')
    expect(auditValue('InvoiceItem', 'Kind', 'Accommodation')).toBe('Проживання')
  })

  it('tells the number of a booking from the number of a room', () => {
    expect(auditFieldName('Booking', 'Number')).toBe('Номер бронювання')
    expect(auditFieldName('Room', 'Number')).toBe('Номер')
  })

  it('shows dates, money and ids as elsewhere, and an unknown field as it comes', () => {
    expect(auditValue('Booking', 'CheckOutDate', '2026-12-09')).toBe('09.12.2026')
    expect(auditValue('Booking', 'TotalPrice', 2500)).toMatch(/^2\s500,00\sгрн$/)
    expect(auditValue('Booking', 'RoomId', '33333333-3333-3333-3333-333333330002')).toBe('33333333…')
    expect(auditValue('Booking', 'Wishes', null)).toBe('—')
    expect(auditFieldName('Booking', 'SomethingNew')).toBe('SomethingNew')
  })
})
