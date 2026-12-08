import { QueryClientProvider } from '@tanstack/react-query'
import { useState } from 'react'
import { BrowserRouter, Route, Routes } from 'react-router'
import { ChangePasswordPage } from '../auth/ChangePasswordPage'
import { LoginPage } from '../auth/LoginPage'
import { FrontDeskPage } from '../features/frontdesk/FrontDeskPage'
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
