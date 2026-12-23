import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import { refreshSession } from '@/api/client'
import { useToast } from '@/components/toast'

interface Payload { id: string; title: string; message: string; link: string }

/** Pushes new notifications to the open page and refreshes what is on screen. */
export function useRealtime(userId: string | undefined) {
  const client = useQueryClient()
  const toast = useToast()
  useEffect(() => {
    if (!userId) return
    let stopped = false
    let timer: ReturnType<typeof setTimeout> | undefined
    const connection = new HubConnectionBuilder().withUrl('/hubs/notifications').configureLogging(LogLevel.None).build()
    connection.on('notification', (n: Payload) => {
      if (!document.querySelector('[role=dialog], form [data-action-bar]')) toast.info(`${n.title}. ${n.message}`, n.link)
      void client.invalidateQueries()
    })

    // The server drops the connection when the access token expires, so renew the session before reconnecting.
    const connect = async (attempt: number) => {
      if (stopped || connection.state !== HubConnectionState.Disconnected) return
      try {
        if (attempt > 0) await refreshSession()
        await connection.start()
      } catch {
        schedule(attempt + 1)
      }
    }
    const schedule = (attempt: number) => {
      if (!stopped) timer = setTimeout(() => void connect(attempt), Math.min(60_000, 1_000 * 2 ** attempt))
    }
    connection.onclose(() => schedule(1))
    timer = setTimeout(() => void connect(0), 0)
    return () => {
      stopped = true
      clearTimeout(timer)
      void connection.stop()
    }
  }, [userId, client, toast])
}
