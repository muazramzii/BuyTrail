import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef } from 'react'
import { useToast } from '@/components/toast'
import { api, ApiError, isStale } from './client'
import type { Lookups } from './types'

type Query = Record<string, string | number | boolean | null | undefined>

export const useGet = <T,>(path: string | null, query?: Query) =>
  useQuery({
    queryKey: [path, query ?? {}],
    queryFn: ({ signal }) => api.get<T>(path!, query, signal),
    enabled: path !== null,
  })

/** Keeps the current rows on screen while the next page loads. */
export const useList = <T,>(path: string, query?: Query) =>
  useQuery({ queryKey: [path, query ?? {}], queryFn: ({ signal }) => api.get<T>(path, query, signal), placeholderData: keepPreviousData })

export const useLookups = (enabled = true) =>
  useQuery({ queryKey: ['/lookups', {}], queryFn: ({ signal }) => api.get<Lookups>('/lookups', undefined, signal), staleTime: 5 * 60_000, enabled })

export interface Command {
  path: string
  body?: unknown
  method?: 'POST' | 'PUT' | 'DELETE'
}

interface CommandOptions<T> {
  success?: string | ((result: T) => string)
  onSuccess?: (result: T) => void
  /** Return true when the form shows the error itself. */
  onError?: (error: ApiError) => boolean | void
}

/**
 * Runs one write. A retry of the same content reuses its idempotency key, so a lost response
 * cannot create a second document.
 */
export function useCommand<T = unknown>({ success, onSuccess, onError }: CommandOptions<T> = {}) {
  const client = useQueryClient()
  const toast = useToast()
  const attempt = useRef<{ content: string; key: string } | null>(null)

  return useMutation<T, ApiError, Command>({
    mutationFn: ({ path, body, method = 'POST' }) => {
      if (method === 'PUT') return api.put<T>(path, body)
      if (method === 'DELETE') return api.delete(path) as Promise<T>
      const content = path + JSON.stringify(body ?? {})
      if (attempt.current?.content !== content) attempt.current = { content, key: crypto.randomUUID() }
      return api.post<T>(path, body, attempt.current.key)
    },
    onSuccess: async (result) => {
      attempt.current = null
      if (success) toast.success(typeof success === 'function' ? success(result) : success)
      onSuccess?.(result)
      await client.invalidateQueries()
    },
    onError: async (error) => {
      // After a lost or failed response the write may still have happened, so the key is kept for the retry.
      if (error.status > 0 && error.status < 500) attempt.current = null
      const handled = onError?.(error)
      if (!handled) toast.error(error.message)
      if (isStale(error)) await client.invalidateQueries()
    },
  })
}
