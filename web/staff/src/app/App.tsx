import { QueryClientProvider } from '@tanstack/react-query'
import { useState } from 'react'
import { BrowserRouter, Route, Routes } from 'react-router'
import { ChangePasswordPage } from '../auth/ChangePasswordPage'
import { LoginPage } from '../auth/LoginPage'
import { InvoicePage, InvoicesPage } from '../features/billing/InvoicesPage'
import { BookingPage } from '../features/bookings/BookingPage'
import { BookingsPage } from '../features/bookings/BookingsPage'
import { NewBookingPage } from '../features/bookings/NewBookingPage'
import { FrontDeskPage } from '../features/frontdesk/FrontDeskPage'
import { GuestsPage } from '../features/guests/GuestsPage'
import { ToastProvider } from '../ui/toasts'
import { Home, NotFound, RequireAuth, RequirePermission } from './guards'
import { Layout } from './Layout'
import { createQueryClient } from './queryClient'

export function AppRoutes() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route
        element={
          <RequireAuth>
            <Layout />
          </RequireAuth>
        }
      >
        <Route index element={<Home />} />
        <Route path="change-password" element={<ChangePasswordPage />} />
        <Route
          path="front-desk"
          element={
            <RequirePermission permission="useFrontDesk">
              <FrontDeskPage />
            </RequirePermission>
          }
        />
        <Route path="bookings" element={<RequirePermission permission="viewBookings"><BookingsPage /></RequirePermission>} />
        <Route path="bookings/new" element={<RequirePermission permission="editBookings"><NewBookingPage /></RequirePermission>} />
        <Route path="bookings/:id" element={<RequirePermission permission="viewBookings"><BookingPage /></RequirePermission>} />
        <Route path="guests" element={<RequirePermission permission="manageGuests"><GuestsPage /></RequirePermission>} />
        <Route path="invoices" element={<RequirePermission permission="viewInvoices"><InvoicesPage /></RequirePermission>} />
        <Route path="invoices/:id" element={<RequirePermission permission="viewInvoices"><InvoicePage /></RequirePermission>} />
        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  )
}

export function App() {
  const [queryClient] = useState(createQueryClient)
  return (
    <QueryClientProvider client={queryClient}>
      <ToastProvider>
        <BrowserRouter>
          <AppRoutes />
        </BrowserRouter>
      </ToastProvider>
    </QueryClientProvider>
  )
}
