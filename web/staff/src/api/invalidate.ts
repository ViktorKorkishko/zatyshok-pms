import { useQueryClient } from '@tanstack/react-query'
import { useCallback } from 'react'

/**
 * Areas of cached data. A change in one area often shows in others (a check-in changes the dashboard, the
 * booking, the room and the invoice), so a done action refreshes every area it touches.
 */
export type Area = 'front-desk' | 'bookings' | 'guests' | 'rooms' | 'invoices' | 'tasks' | 'issues' | 'staff' | 'audit'

export function useRefresh() {
  const queryClient = useQueryClient()
  return useCallback(
    (...areas: Area[]) => Promise.all(areas.map((area) => queryClient.invalidateQueries({ queryKey: [area] }))),
    [queryClient],
  )
}
