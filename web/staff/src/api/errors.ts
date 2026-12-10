/**
 * An error answer of the API. The API returns ProblemDetails in Ukrainian (the title of the status code, the exact
 * reason in detail, errors by field for 400), so the text is shown to the user as it is.
 */
export class ApiError extends Error {
  readonly status: number
  readonly title?: string
  readonly detail?: string
  readonly fieldErrors: Record<string, string[]>
  readonly correlationId?: string

  constructor(status: number, body?: unknown) {
    const problem = asProblem(body)
    super(problem.detail ?? problem.title ?? defaultMessage(status))
    this.name = 'ApiError'
    this.status = status
    this.title = problem.title
    this.detail = problem.detail
    this.fieldErrors = problem.errors ?? {}
    this.correlationId = problem.correlationId
  }

  /** The first message for a field of the form (the API names fields as the request does: roomId, checkIn). */
  fieldError(name: string): string | undefined {
    const key = Object.keys(this.fieldErrors).find((k) => k.toLowerCase() === name.toLowerCase())
    return key ? this.fieldErrors[key]?.[0] : undefined
  }
}

/** No answer at all: the API is down or the network is lost. */
export class NetworkError extends Error {
  constructor() {
    super("Немає зв'язку з сервером. Перевірте мережу і спробуйте ще раз.")
    this.name = 'NetworkError'
  }
}

interface Problem {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
  correlationId?: string
}

function asProblem(body: unknown): Problem {
  if (typeof body !== 'object' || body === null) {
    return {}
  }

  const value = body as Record<string, unknown>
  const text = (key: string) => (typeof value[key] === 'string' ? (value[key] as string) : undefined)
  const errors =
    typeof value.errors === 'object' && value.errors !== null ? (value.errors as Record<string, string[]>) : undefined
  return { title: text('title'), detail: text('detail'), errors, correlationId: text('correlationId') }
}

/**
 * The API does not answer behind the web server (502, 503, 504): the page says what to do, including the regulation
 * for working without the system (the user guide, section 10).
 */
export const gatewayMessage =
  'Система тимчасово недоступна. Спробуйте ще раз за хвилину; якщо вона не працює понад 5 хвилин, повідомте ' +
  'ІТ-відділ і працюйте за паперовим журналом (посібник користувача, розділ 10).'

/** The status of an answer of the web server in front of the API when the API is down or does not answer. */
export function isGatewayError(error: unknown): boolean {
  return error instanceof ApiError && [502, 503, 504].includes(error.status)
}

function defaultMessage(status: number): string {
  switch (status) {
    case 401:
      return 'Сесія завершилася. Увійдіть знову.'
    case 403:
      return 'Ця дія недоступна для вашої ролі.'
    case 404:
      return 'Запис не знайдено.'
    case 502:
    case 503:
    case 504:
      return gatewayMessage
    default:
      return status >= 500 ? 'Помилка сервера. Спробуйте пізніше.' : `Запит не виконано (код ${status}).`
  }
}

/** The text to show for any error of a request. */
export function errorMessage(error: unknown): string {
  if (error instanceof ApiError || error instanceof NetworkError) {
    return error.message
  }

  return 'Сталася неочікувана помилка. Оновіть сторінку.'
}

/** The message of the API for a field of the form, if the error is about that field. */
export function fieldError(error: unknown, name: string): string | undefined {
  return error instanceof ApiError ? error.fieldError(name) : undefined
}
