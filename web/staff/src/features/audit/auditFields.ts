import {
  bookingSourceNames,
  bookingStatusNames,
  formatDate,
  formatDateTime,
  formatMoney,
  invoiceStatusNames,
  paymentKindNames,
  paymentMethodNames,
  priorityNames,
  roomStatusNames,
  taskStatusNames,
  taskTypeNames,
  userStatusNames,
} from '../../format'

/**
 * The changed fields of the audit log in the words of the workplace: the API keeps the names of the properties and
 * the values of the enums as they are in the code (Status: Free → Dirty), which the staff should not have to decode.
 */
const fieldNames: Record<string, string> = {
  Amenities: 'Зручності',
  Amount: 'Сума',
  AssignedAtUtc: 'Призначено',
  AssignedToUserId: 'Покоївка',
  BookingId: 'Бронювання',
  CancellationReason: 'Причина скасування',
  CancelledAtUtc: 'Скасовано',
  Capacity: 'Місткість',
  CheckedInAtUtc: 'Заселено',
  CheckedOutAtUtc: 'Виселено',
  CheckInDate: 'Заїзд',
  CheckOutDate: 'Виїзд',
  ClosedAtUtc: 'Закрито',
  CompletedAtUtc: 'Виконано',
  CorporateClientId: 'Корпоративний клієнт',
  CreatedAtUtc: 'Створено',
  CreatedByUserId: 'Автор',
  Description: 'Позиція',
  Email: 'Пошта',
  Floor: 'Поверх',
  FreeCancellationUntilUtc: 'Безкоштовне скасування до',
  FullName: 'ПІБ',
  GuestId: 'Гість',
  GuestsCount: 'Гостей',
  HotelId: 'Готель',
  InvoiceId: 'Рахунок',
  IsActive: 'Діє',
  Kind: 'Вид',
  Method: 'Спосіб',
  MustChangePassword: 'Треба змінити тимчасовий пароль',
  Note: 'Примітка',
  Notes: 'Примітки',
  OpenedAtUtc: 'Відкрито',
  PaidAtUtc: 'Сплачено',
  Priority: 'Пріоритет',
  Quantity: 'Кількість',
  RoleId: 'Роль',
  RoomCategoryId: 'Категорія',
  RoomId: 'Номер',
  ServiceDate: 'Дата',
  ServiceId: 'Послуга',
  Source: 'Джерело',
  StartedAtUtc: 'Розпочато',
  Status: 'Стан',
  TotalPrice: 'Вартість',
  Type: 'Прибирання',
  UnitPrice: 'Ціна',
  VoidedAtUtc: 'Анульовано',
  VoidedByUserId: 'Анулював(-ла)',
  VoidReason: 'Причина анулювання',
  Wishes: 'Побажання',
}

/** Field names that differ by the entity: the number of a booking is not the number of a room. */
const entityFieldNames: Record<string, Record<string, string>> = {
  Booking: { Number: 'Номер бронювання' },
  Room: { Number: 'Номер' },
  Invoice: { Number: 'Номер рахунку' },
}

const statusNames: Record<string, Record<string, string>> = {
  Booking: bookingStatusNames,
  Room: roomStatusNames,
  HousekeepingTask: taskStatusNames,
  Invoice: invoiceStatusNames,
  User: userStatusNames,
}

const kindNames: Record<string, Record<string, string>> = {
  Payment: paymentKindNames,
  InvoiceItem: { Accommodation: 'Проживання', Service: 'Послуга' },
}

const moneyFields = new Set(['Amount', 'TotalPrice', 'UnitPrice'])
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const isoDate = /^\d{4}-\d{2}-\d{2}$/
const isoDateTime = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/

/** The name of a changed field; an unknown one is shown as the API sends it. */
export function auditFieldName(entityType: string, field: string): string {
  return entityFieldNames[entityType]?.[field] ?? fieldNames[field] ?? field
}

/** A value of a changed field as the workplace shows it elsewhere: Ukrainian states, dates, money, «так»/«ні». */
export function auditValue(entityType: string, field: string, value: unknown): string {
  if (value === null || value === undefined || value === '') {
    return '—'
  }

  if (typeof value === 'boolean') {
    return value ? 'так' : 'ні'
  }

  if (typeof value === 'number') {
    if (moneyFields.has(field)) {
      return formatMoney(value)
    }

    return field === 'Priority' ? (priorityNames[value] ?? String(value)) : String(value)
  }

  if (typeof value !== 'string') {
    return JSON.stringify(value)
  }

  const named =
    (field === 'Status' && statusNames[entityType]?.[value]) ||
    (field === 'Kind' && kindNames[entityType]?.[value]) ||
    (field === 'Type' && entityType === 'HousekeepingTask' && taskTypeNames[value as keyof typeof taskTypeNames]) ||
    (field === 'Source' && bookingSourceNames[value as keyof typeof bookingSourceNames]) ||
    (field === 'Method' && paymentMethodNames[value as keyof typeof paymentMethodNames])
  if (named) {
    return named
  }

  if (uuid.test(value)) {
    // Ids are long and say little to a person: the start is enough to tell them apart.
    return `${value.slice(0, 8)}…`
  }

  if (isoDate.test(value)) {
    return formatDate(value)
  }

  return isoDateTime.test(value) ? formatDateTime(value) : value
}
