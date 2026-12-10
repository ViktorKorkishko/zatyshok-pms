import { describe, expect, it } from 'vitest'
import { addDays, formatDate, formatMoney, formatPercent, nightsWord } from './format'

describe('format', () => {
  it('writes money with spaces between thousands and the currency', () => {
    expect(formatMoney(2500)).toBe('2 500,00 грн')
    expect(formatMoney(-150.5)).toBe('-150,50 грн')
    expect(formatMoney(null)).toBe('—')
  })

  it('writes a date of the API without shifting it by the time zone', () => {
    expect(formatDate('2027-03-10')).toBe('10.03.2027')
    expect(formatDate(null)).toBe('—')
  })

  it('adds days across the end of a month and a year', () => {
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01')
    expect(addDays('2027-03-01', -1)).toBe('2027-02-28')
  })

  it('agrees the word «ніч» with the number', () => {
    expect([1, 2, 5, 11, 21, 22].map((n) => `${n} ${nightsWord(n)}`)).toEqual([
      '1 ніч',
      '2 ночі',
      '5 ночей',
      '11 ночей',
      '21 ніч',
      '22 ночі',
    ])
  })

  it('writes a percent with one decimal place at most', () => {
    expect(formatPercent(66.666)).toBe('66,7 %')
    expect(formatPercent(null)).toBe('—')
  })
})
