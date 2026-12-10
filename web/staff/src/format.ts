import type {
  AuditAction,
  BookingSource,
  BookingStatus,
  DocumentType,
  HousekeepingTaskStatus,
  HousekeepingTaskType,
  InvoiceStatus,
  PaymentKind,
  PaymentMethod,
  RoomStatus,
  UserStatus,
} from './api/types'

const money = new Intl.NumberFormat('uk-UA', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const dateTime = new Intl.DateTimeFormat('uk-UA', {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
})
const time = new Intl.DateTimeFormat('uk-UA', { hour: '2-digit', minute: '2-digit' })

/** 2500 → «2 500,00 грн». Intl puts a narrow no-break space between thousands; a plain one reads the same. */
export function formatMoney(amount: number | null | undefined): string {
  return amount === null || amount === undefined ? '—' : `${money.format(amount).replace(/[\u00a0\u202f]/g, ' ')} грн`
}

/** A date of the API (yyyy-MM-dd) as 10.03.2027; the date has no time zone, so it is not converted. */
export function formatDate(date: string | null | undefined): string {
  if (!date) {
    return '—'
  }

  const [year, month, day] = date.split('-')
  return `${day}.${month}.${year}`
}

/** A UTC moment of the API in the time of the computer (the hotels are in Europe/Kyiv). */
export function formatDateTime(utc: string | null | undefined): string {
  return utc ? dateTime.format(new Date(utc)).replace(',', '') : '—'
}

export function formatTime(utc: string | null | undefined): string {
  return utc ? time.format(new Date(utc)) : '—'
}

export function formatPercent(value: number | null | undefined): string {
  return value === null || value === undefined ? '—' : `${value.toLocaleString('uk-UA', { maximumFractionDigits: 1 })} %`
}

/** Today in the time of the computer as yyyy-MM-dd. */
export function todayIso(now: Date = new Date()): string {
  return toIsoDate(now)
}

export function toIsoDate(date: Date): string {
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`
}

/** yyyy-MM-dd plus days, without time zones. */
export function addDays(date: string, days: number): string {
  const [year, month, day] = date.split('-').map(Number)
  const result = new Date(Date.UTC(year, month - 1, day + days))
  return result.toISOString().slice(0, 10)
}

/** The Ukrainian form of a word after a number: 1 ніч, 2 ночі, 5 ночей, 11 ночей, 21 ніч. */
export function plural(count: number, one: string, few: string, many: string): string {
  const lastTwo = count % 100
  const last = count % 10
  if (lastTwo >= 11 && lastTwo <= 14) {
    return many
  }

  return last === 1 ? one : last >= 2 && last <= 4 ? few : many
}

export function nightsWord(count: number): string {
  return plural(count, 'ніч', 'ночі', 'ночей')
}

export const bookingStatusNames: Record<BookingStatus, string> = {
  New: 'Нове',
  Confirmed: 'Підтверджене',
  CheckedIn: 'Гість проживає',
  Completed: 'Завершене',
  Cancelled: 'Скасоване',
  NoShow: 'Неявка',
}

export const bookingSourceNames: Record<BookingSource, string> = {
  Portal: 'Портал',
  Phone: 'Телефон',
  Email: 'Пошта',
  WalkIn: 'Особисто',
  Agency: 'Агенція',
}

export const roomStatusNames: Record<RoomStatus, string> = {
  Free: 'Вільний',
  Reserved: 'Заброньований',
  Occupied: 'Зайнятий',
  Dirty: 'Потребує прибирання',
  OutOfOrder: 'На ремонті',
}

export const taskStatusNames: Record<HousekeepingTaskStatus, string> = {
  New: 'Нове',
  Assigned: 'Призначене',
  InProgress: 'Виконується',
  Done: 'Виконане',
  Cancelled: 'Скасоване',
}

export const taskTypeNames: Record<HousekeepingTaskType, string> = {
  AfterDeparture: 'Після виїзду',
  Routine: 'Поточне',
  Deep: 'Генеральне',
}

/** The task as a housekeeper reads it on a card or in a question: «Прибирання після виїзду». */
export const taskTitleNames: Record<HousekeepingTaskType, string> = {
  AfterDeparture: 'Прибирання після виїзду',
  Routine: 'Поточне прибирання',
  Deep: 'Генеральне прибирання',
}

export const priorityNames: Record<number, string> = { 1: 'Високий', 2: 'Звичайний', 3: 'Низький' }

export const invoiceStatusNames: Record<InvoiceStatus, string> = {
  Open: 'Відкритий',
  PartiallyPaid: 'Частково оплачений',
  Paid: 'Оплачений',
  Voided: 'Анульований',
}

export const paymentMethodNames: Record<PaymentMethod, string> = {
  Cash: 'Готівка',
  Card: 'Картка',
  BankTransfer: 'Банківський переказ',
}

export const paymentKindNames: Record<PaymentKind, string> = { Payment: 'Оплата', Refund: 'Повернення' }

export const documentTypeNames: Record<DocumentType, string> = {
  Passport: 'Паспорт громадянина України',
  IdCard: 'ID-картка',
  ForeignPassport: 'Закордонний паспорт',
  Other: 'Інший документ',
}

export const userStatusNames: Record<UserStatus, string> = {
  PendingConfirmation: 'Не підтверджений',
  Active: 'Активний',
  Blocked: 'Заблокований',
}

export const auditActionNames: Record<AuditAction, string> = {
  Create: 'Створення',
  Update: 'Зміна',
  Delete: 'Видалення',
  StatusChange: 'Зміна статусу',
  Login: 'Вхід',
  LoginFailed: 'Невдалий вхід',
  Lockout: 'Блокування входу',
  PasswordChange: 'Зміна пароля',
}
