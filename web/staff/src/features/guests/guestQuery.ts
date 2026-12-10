/** The search query: digits and «+» are a phone, «@» an e-mail, anything else the last name. */
export function guestQuery(text: string): { lastName?: string; phone?: string; email?: string } {
  const value = text.trim()
  if (value === '') {
    return {}
  }

  if (value.includes('@')) {
    return { email: value }
  }

  return /^[+\d\s()-]+$/.test(value) ? { phone: value.replace(/[\s()-]/g, '') } : { lastName: value }
}
