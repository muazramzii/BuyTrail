import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import { ApiError } from '@/api/client'
import { App } from '@/app'
import { AuthProvider } from '@/auth/auth'
import { AppBoundary } from '@/components/boundary'
import { ToastProvider } from '@/components/toast'
import './index.css'

const client = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 15_000,
      retry: (count, error) => count < 2 && error instanceof ApiError && (error.status === 0 || error.status >= 500),
    },
  },
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={client}>
      {/* Filters live in the address. With transitions, their inputs would snap back until the next render. */}
      <BrowserRouter useTransitions={false}>
        <AppBoundary>
          <ToastProvider>
            <AuthProvider>
              <App />
            </AuthProvider>
          </ToastProvider>
        </AppBoundary>
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
)
