import { useQuery } from '@tanstack/react-query'
import { api, unwrap } from './client'
import type { Room } from './types'

/** Reference lists that rarely change: hotels, room categories and services; kept for 10 minutes. */
const referenceStaleTime = 10 * 60_000

export function useHotels() {
  return useQuery({
    queryKey: ['hotels'],
    queryFn: async () => (await unwrap(api.GET('/api/v1/hotels', { params: { query: { pageSize: 100 } } }))).items,
    staleTime: referenceStaleTime,
  })
}

export function useRoomCategories() {
  return useQuery({
    queryKey: ['room-categories'],
    queryFn: async () =>
      (await unwrap(api.GET('/api/v1/room-categories', { params: { query: { isActive: true, pageSize: 100 } } }))).items,
    staleTime: referenceStaleTime,
  })
}

export function useServices(enabled = true) {
  return useQuery({
    queryKey: ['services'],
    queryFn: async () =>
      (await unwrap(api.GET('/api/v1/services', { params: { query: { isActive: true, pageSize: 100 } } }))).items,
    staleTime: referenceStaleTime,
    enabled,
  })
}

export function useHousekeepers(hotelId: string | undefined, enabled = true) {
  return useQuery({
    queryKey: ['housekeepers', hotelId ?? 'own'],
    queryFn: () =>
      unwrap(api.GET('/api/v1/housekeeping-tasks/housekeepers', { params: { query: { hotelId } } })),
    enabled,
  })
}

/** The name of a hotel by its id, from the cached list. */
export function useHotelName(hotelId: string | null | undefined): string | undefined {
  const hotels = useHotels()
  return hotels.data?.find((hotel) => hotel.id === hotelId)?.name
}

/**
 * All rooms of a hotel, page by page: the grid of rooms and the choice of a room need the whole hotel. An employee
 * of a hotel gets the rooms of their hotel without the id; the administrator of the network names the hotel.
 */
export function useHotelRooms(hotelId: string | undefined, { isActive = true, enabled = true } = {}) {
  return useQuery({
    queryKey: ['rooms', 'hotel', hotelId ?? 'own', isActive],
    queryFn: async () => {
      const rooms: Room[] = []
      for (let page = 1; ; page++) {
        const result = await unwrap(
          api.GET('/api/v1/rooms', { params: { query: { hotelId, isActive, page, pageSize: 100 } } }),
        )
        rooms.push(...result.items)
        if (page >= result.totalPages) {
          return rooms
        }
      }
    },
    enabled,
  })
}

/** Staff roles with the sign of the roles that work in one hotel (UC-10 A1). */
export function useRoles(enabled = true) {
  return useQuery({
    queryKey: ['roles'],
    queryFn: () => unwrap(api.GET('/api/v1/roles')),
    staleTime: referenceStaleTime,
    enabled,
  })
}
