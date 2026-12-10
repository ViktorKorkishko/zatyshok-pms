import { QueryClient } from '@tanstack/react-query'
import { ApiError, isGatewayError } from '../api/errors'

export function createQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        // A refusal of the API (4xx) does not change on a repeat; a server error or a lost network may. When the API
        // is down, one repeat is enough: the page tells the user at once what to do instead of loading for a minute.
        retry: (count, error) =>
          !(error instanceof ApiError && error.status < 500) && count < (isGatewayError(error) ? 1 : 2),
        staleTime: 15_000,
      },
    },
  })
}
