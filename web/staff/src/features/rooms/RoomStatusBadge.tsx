import type { Room, RoomStatus } from '../../api/types'
import { roomStatusNames } from '../../format'
import { Badge, type Tone } from '../../ui/controls'

const tones: Record<RoomStatus, Tone> = {
  Free: 'success',
  Reserved: 'info',
  Occupied: 'neutral',
  Dirty: 'warning',
  OutOfOrder: 'danger',
}

export function RoomStatusBadge({ room }: { room: Pick<Room, 'status' | 'isActive'> }) {
  return room.isActive ? (
    <Badge tone={tones[room.status]}>{roomStatusNames[room.status]}</Badge>
  ) : (
    <Badge tone="muted">Деактивований</Badge>
  )
}
