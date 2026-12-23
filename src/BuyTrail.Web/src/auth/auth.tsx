import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createContext, useContext, useEffect, useMemo, type ReactNode } from 'react'
import { Navigate, useLocation } from 'react-router-dom'
import { api, ApiError, setSignedOutHandler } from '@/api/client'
import type { MeDto } from '@/api/types'
import { Failure, Forbidden, Loading } from '@/components/states'

interface Auth {
  user: MeDto | null
  can: (permission: string) => boolean
  signIn: (email: string, password: string) => Promise<MeDto>
  signOut: () => Promise<void>
}

const Context = createContext<Auth | null>(null)
const key = ['/auth/me']

export function AuthProvider({ children }: { children: ReactNode }) {
  const client = useQueryClient()
  const me = useQuery({
    queryKey: key,
    queryFn: ({ signal }) => api.get<MeDto>('/auth/me', undefined, signal).catch((error) => {
      if (error instanceof ApiError && error.status === 401) return null
      throw error
    }),
    staleTime: Infinity,
  })

  useEffect(() => setSignedOutHandler(() => client.setQueryData(key, null)), [client])

  const user = me.data ?? null
  const value = useMemo<Auth>(() => ({
    user,
    can: (permission) => user?.permissions.includes(permission) ?? false,
    signIn: async (email, password) => {
      await api.post('/auth/login', { email, password })
      const signedIn = await api.get<MeDto>('/auth/me')
      // Nothing cached for the previous person may show for the next one.
      client.removeQueries({ predicate: (q) => q.queryKey[0] !== key[0] })
      client.setQueryData(key, signedIn)
      return signedIn
    },
    signOut: async () => {
      await api.post('/auth/logout').catch(() => undefined)
      client.removeQueries({ predicate: (q) => q.queryKey[0] !== key[0] })
      client.setQueryData(key, null)
    },
  }), [user, client])

  if (me.isPending) return <Loading what="your account" />
  if (me.isError) return <Failure error={me.error} what="application" retry={() => void me.refetch()} />
  return <Context.Provider value={value}>{children}</Context.Provider>
}

export function useAuth() {
  const value = useContext(Context)
  if (!value) throw new Error('useAuth needs AuthProvider')
  return value
}

export function RequireSignIn({ children }: { children: ReactNode }) {
  const { user } = useAuth()
  const location = useLocation()
  if (!user) return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />
  if (user.mustChangePassword && location.pathname !== '/change-password') return <Navigate to="/change-password" replace />
  return children
}

export function Allow({ permission, children }: { permission: string; children: ReactNode }) {
  return useAuth().can(permission) ? children : <Forbidden />
}
