import type { BookingStatus } from '../../api/types'
import { bookingStatusNames } from '../../format'
import { Badge, type Tone } from '../../ui/controls'

const tones: Record<BookingStatus, Tone> = {
  New: 'warning',
  Confirmed: 'info',
  CheckedIn: 'success',
  Completed: 'neutral',
  Cancelled: 'muted',
  NoShow: 'danger',
}

export function BookingStatusBadge({ status }: { status: BookingStatus }) {
  return <Badge tone={tones[status]}>{bookingStatusNames[status]}</Badge>
}
