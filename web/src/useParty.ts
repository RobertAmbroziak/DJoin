import { useCallback, useEffect, useRef, useState } from 'react'
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr'
import { api, API_BASE, ApiError, getToken, type SessionState } from './api'

export interface Toast { id: number; message: string; kind: string }
export interface Progress { itemId: string; positionMs: number; durationMs?: number | null; isPlaying: boolean; receivedAt: number }

/** Stan imprezy + połączenie SignalR (stateChanged / notify / progress). */
export function useParty(code: string) {
  const [state, setState] = useState<SessionState | null>(null)
  const [error, setError] = useState<ApiError | null>(null)
  const [toasts, setToasts] = useState<Toast[]>([])
  const [progress, setProgress] = useState<Progress | null>(null)
  const [connected, setConnected] = useState(false)
  const refreshTimer = useRef<number | undefined>(undefined)
  const token = getToken(code)

  const toast = useCallback((message: string, kind = 'info') => {
    const id = Date.now() + Math.random()
    setToasts(t => [...t.slice(-3), { id, message, kind }])
    window.setTimeout(() => setToasts(t => t.filter(x => x.id !== id)), kind === 'error' ? 7000 : 4000)
  }, [])

  const refresh = useCallback(async () => {
    try {
      setState(await api.state(code))
      setError(null)
    } catch (e) {
      if (e instanceof ApiError) setError(e)
    }
  }, [code])

  const scheduleRefresh = useCallback(() => {
    window.clearTimeout(refreshTimer.current)
    refreshTimer.current = window.setTimeout(refresh, 120)
  }, [refresh])

  useEffect(() => {
    if (!token) return
    refresh()
    const conn: HubConnection = new HubConnectionBuilder()
      .withUrl(`${API_BASE}/hubs/party`, { withCredentials: false })
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000, 10000, 30000])
      .configureLogging(LogLevel.Warning)
      .build()
    conn.on('stateChanged', scheduleRefresh)
    conn.on('notify', (n: { message: string; kind: string }) => toast(n.message, n.kind))
    conn.on('progress', (p: Omit<Progress, 'receivedAt'>) => setProgress({ ...p, receivedAt: Date.now() }))
    const join = async () => {
      await conn.invoke('Join', code, token)
      setConnected(true)
      refresh()
    }
    conn.onreconnecting(() => setConnected(false))
    conn.onreconnected(() => { join().catch(() => {}) })
    conn.onclose(() => setConnected(false))
    let stopped = false
    const start = async () => {
      try {
        await conn.start()
        await join()
      } catch {
        if (!stopped) window.setTimeout(start, 3000)
      }
    }
    start()
    // po powrocie do aplikacji (telefon wybudzony) – odśwież
    const onVisible = () => { if (document.visibilityState === 'visible') refresh() }
    document.addEventListener('visibilitychange', onVisible)
    return () => {
      stopped = true
      document.removeEventListener('visibilitychange', onVisible)
      if (conn.state !== HubConnectionState.Disconnected) conn.stop()
    }
  }, [code, token, refresh, scheduleRefresh, toast])

  return { state, error, toasts, toast, progress, connected, refresh }
}
