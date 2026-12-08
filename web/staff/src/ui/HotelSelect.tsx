import { useHotels } from '../api/lookups'

interface HotelSelectProps {
  id?: string
  value: string
  onChange: (hotelId: string) => void
  /** Text of the empty option («Усі готелі»); without it a hotel must be chosen. */
  allLabel?: string
  required?: boolean
}

/** Hotel choice for employees of the whole network; an employee of a hotel works only with that hotel. */
export function HotelSelect({ id, value, onChange, allLabel, required }: HotelSelectProps) {
  const hotels = useHotels()
  return (
    <select id={id} value={value} required={required} onChange={(event) => onChange(event.target.value)}>
      <option value="">{allLabel ?? 'Оберіть готель'}</option>
      {hotels.data?.map((hotel) => (
        <option key={hotel.id} value={hotel.id}>
          {hotel.name}
          {hotel.isActive ? '' : ' (неактивний)'}
        </option>
      ))}
    </select>
  )
}
