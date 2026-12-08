import { QueryClientProvider } from '@tanstack/react-query'
import { useState, type ReactNode } from 'react'
import { BrowserRouter, Route, Routes } from 'react-router'
import { ChangePasswordPage } from '../auth/ChangePasswordPage'
import { ForgotPasswordPage } from '../auth/ForgotPasswordPage'
import { LoginPage } from '../auth/LoginPage'
import { ResetPasswordPage } from '../auth/ResetPasswordPage'
import type { Permission } from '../auth/roles'
import { AuditPage } from '../features/audit/AuditPage'
import { InvoicePage, InvoicesPage } from '../features/billing/InvoicesPage'
import { BookingPage } from '../features/bookings/BookingPage'
import { BookingsPage } from '../features/bookings/BookingsPage'
import { NewBookingPage } from '../features/bookings/NewBookingPage'
import { FrontDeskPage } from '../features/frontdesk/FrontDeskPage'
import { GuestsPage } from '../features/guests/GuestsPage'
import { HousekeepingPage } from '../features/housekeeping/HousekeepingPage'
import { MyTasksPage } from '../features/housekeeping/MyTasksPage'
import { MaintenancePage } from '../features/maintenance/MaintenancePage'
import { ReportsPage } from '../features/reports/ReportsPage'
import { RoomsPage } from '../features/rooms/RoomsPage'
import { StaffPage } from '../features/staff/StaffPage'
import { ToastProvider } from '../ui/toasts'
import { Home, NotFound, RequireAuth, RequirePermission } from './guards'
import { Layout } from './Layout'
import { createQueryClient } from './queryClient'

/** The pages of the workplace and who may open them; the menu in roles.ts follows the same permissions. */
const pages: { path: string; permission: Permission; element: ReactNode }[] = [
  { path: 'front-desk', permission: 'useFrontDesk', element: <FrontDeskPage /> },
  { path: 'my-tasks', permission: 'doOwnTasks', element: <MyTasksPage /> },
  { path: 'bookings', permission: 'viewBookings', element: <BookingsPage /> },
  { path: 'bookings/new', permission: 'editBookings', element: <NewBookingPage /> },
  { path: 'bookings/:id', permission: 'viewBookings', element: <BookingPage /> },
  { path: 'guests', permission: 'manageGuests', element: <GuestsPage /> },
  { path: 'housekeeping', permission: 'manageTasks', element: <HousekeepingPage /> },
  { path: 'rooms', permission: 'viewRooms', element: <RoomsPage /> },
  { path: 'maintenance', permission: 'viewIssues', element: <MaintenancePage /> },
  { path: 'invoices', permission: 'viewInvoices', element: <InvoicesPage /> },
  { path: 'invoices/:id', permission: 'viewInvoices', element: <InvoicePage /> },
  { path: 'reports', permission: 'viewOccupancy', element: <ReportsPage /> },
  { path: 'staff', permission: 'manageStaff', element: <StaffPage /> },
  { path: 'audit', permission: 'viewAudit', element: <AuditPage /> },
]

export function AppRoutes() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route path="/forgot-password" element={<ForgotPasswordPage />} />
      <Route path="/reset-password" element={<ResetPasswordPage />} />
      <Route
        element={
          <RequireAuth>
            <Layout />
          </RequireAuth>
        }
      >
        <Route index element={<Home />} />
        <Route path="change-password" element={<ChangePasswordPage />} />
        {pages.map(({ path, permission, element }) => (
          <Route key={path} path={path} element={<RequirePermission permission={permission}>{element}</RequirePermission>} />
        ))}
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
