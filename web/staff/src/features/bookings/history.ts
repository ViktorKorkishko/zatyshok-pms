import type { Booking, BookingStatus } from '../../api/types'
import { bookingStatusNames, formatDate, formatDateTime, formatMoney } from '../../format'

type HistoryEntry = Booking['history'][number]

const fieldNames: Record<string, string> = {
  CheckInDate: 'Дата заїзду',
  CheckOutDate: 'Дата виїзду',
  TotalPrice: 'Вартість',
  FreeCancellationUntilUtc: 'Безкоштовне скасування до',
  RoomCategoryId: 'Категорія номера',
  GuestsCount: 'Кількість гостей',
  Wishes: 'Побажання',
  RoomId: 'Номер',
  Status: 'Статус',
}

/** A value of the history as the API stores it (invariant text) in the form a person reads. */
function value(field: string | null, text: string | null, categories: Map<string, string>): string {
  if (text === null || text === '') {
    return '—'
  }

  switch (field) {
    case 'CheckInDate':
    case 'CheckOutDate':
      return formatDate(text)
    case 'TotalPrice':
      return formatMoney(Number(text))
    case 'FreeCancellationUntilUtc':
      return formatDateTime(text)
    case 'Status':
      return bookingStatusNames[text as BookingStatus] ?? text
    case 'RoomCategoryId':
      return categories.get(text) ?? 'інша категорія'
    case 'RoomId':
      return 'закріплено номер'
    default:
      return text
  }
}

/** One line of the history of a booking (FR-17): what changed, from what to what. */
export function describe(entry: HistoryEntry, categories: Map<string, string>): string {
  switch (entry.eventType) {
    case 'Created':
      return 'Бронювання створено'
    case 'PaymentRecorded':
      return entry.comment ?? 'Записано оплату'
    case 'StatusChanged':
      return `Статус: ${value('Status', entry.oldValue, categories)} → ${value('Status', entry.newValue, categories)}`
    default: {
      const field = entry.fieldName ?? ''
      if (field === 'RoomId') {
        return entry.newValue ? 'Закріплено номер' : 'Знято закріплення номера'
      }

      return `${fieldNames[field] ?? field}: ${value(field, entry.oldValue, categories)} → ${value(field, entry.newValue, categories)}`
    }
  }
}

/** The kinds of events of the history, for its filter (UC-17, step 3). */
export const historyEventNames: Record<HistoryEntry['eventType'], string> = {
  Created: 'Створення',
  FieldChanged: 'Зміни полів',
  StatusChanged: 'Зміни статусу',
  PaymentRecorded: 'Платежі',
}

export const letterTypeNames: Record<string, string> = {
  BookingConfirmed: 'Підтвердження бронювання',
  BookingChanged: 'Зміна бронювання',
  BookingCancelled: 'Скасування бронювання',
}

export const letterStatusNames: Record<string, string> = {
  Pending: 'У черзі',
  Sent: 'Надіслано',
  Failed: 'Не надіслано',
}
