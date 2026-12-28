import { useEffect, useRef, useState } from 'react'
import { api, type NowPlaying } from '../api'
import { loadYouTube, YTState, ytErrorText, type YTPlayer } from '../youtube'

/**
 * Tryb odtwarzacza – działa na telefonie hosta (podłączonym do głośnika BT w ustawieniach systemu).
 * Odtwarza utwory YouTube w osadzonym odtwarzaczu i raportuje postęp/koniec do serwera.
 * Utwory Spotify gra aplikacja Spotify (sterowana z serwera), tu tylko zatrzymujemy YouTube.
 * Ekran musi pozostać włączony (Wake Lock) – przeglądarka nie gra YouTube w tle.
 */
export default function HostPlayer({ code, now, onError }: { code: string; now: NowPlaying | null | undefined; onError: (m: string) => void }) {
  const box = useRef<HTMLDivElement>(null)
  const player = useRef<YTPlayer | null>(null)
  const [ready, setReady] = useState(false)
  const [wakeLock, setWakeLock] = useState<'on' | 'off' | 'unsupported'>('off')
  const current = useRef<{ itemId?: string; videoId?: string }>({})
  const endedSent = useRef<string | null>(null)
  const nowRef = useRef(now)
  nowRef.current = now

  // --- Wake Lock: ekran nie gaśnie ---
  useEffect(() => {
    let lock: WakeLockSentinel | null = null
    let cancelled = false
    const acquire = async () => {
      if (!('wakeLock' in navigator)) { setWakeLock('unsupported'); return }
      try {
        lock = await navigator.wakeLock.request('screen')
        if (cancelled) { lock.release(); return }
        setWakeLock('on')
        lock.addEventListener('release', () => setWakeLock('off'))
      } catch { setWakeLock('off') }
    }
    const onVis = () => { if (document.visibilityState === 'visible') acquire() }
    acquire()
    document.addEventListener('visibilitychange', onVis)
    return () => { cancelled = true; document.removeEventListener('visibilitychange', onVis); lock?.release() }
  }, [])

  const sendEnded = (itemId: string, error?: string) => {
    if (endedSent.current === itemId) return
    endedSent.current = itemId
    api.ended(code, itemId, error).catch(e => onError(e.message))
  }

  const sendProgress = () => {
    const p = player.current
    const n = nowRef.current
    if (!p || !n || n.track.source !== 'youTube' || current.current.itemId !== n.track.id) return
    const st = p.getPlayerState()
    const dur = p.getDuration()
    api.progress(code, {
      itemId: n.track.id,
      positionMs: Math.round(p.getCurrentTime() * 1000),
      durationMs: dur > 0 ? Math.round(dur * 1000) : undefined,
      isPlaying: st === YTState.PLAYING
    }).catch(() => {})
  }

  // --- utworzenie odtwarzacza YouTube ---
  useEffect(() => {
    let destroyed = false
    loadYouTube().then(YT => {
      if (destroyed || !box.current) return
      const el = document.createElement('div')
      box.current.appendChild(el)
      player.current = new YT.Player(el, {
        width: '100%', height: '100%',
        playerVars: { playsinline: 1, rel: 0, autoplay: 1, controls: 1 },
        events: {
          onReady: () => setReady(true),
          onStateChange: e => {
            const n = nowRef.current
            if (!n || n.track.source !== 'youTube' || current.current.itemId !== n.track.id) return
            if (e.data === YTState.ENDED) sendEnded(n.track.id)
            if (e.data === YTState.PLAYING || e.data === YTState.PAUSED) sendProgress()
          },
          onError: e => {
            const n = nowRef.current
            if (n && n.track.source === 'youTube') sendEnded(n.track.id, ytErrorText[e.data] ?? `błąd ${e.data}`)
          }
        }
      })
    })
    return () => { destroyed = true; player.current?.destroy(); player.current = null }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // --- reakcja na zmianę bieżącego utworu / pauzy ---
  useEffect(() => {
    const p = player.current
    if (!ready || !p) return
    if (!now || now.track.source !== 'youTube') {
      if (current.current.videoId) { p.stopVideo(); current.current = {} }
      return
    }
    if (current.current.itemId !== now.track.id) {
      current.current = { itemId: now.track.id, videoId: now.track.externalId }
      p.loadVideoById(now.track.externalId)
      if (now.isPaused) window.setTimeout(() => p.pauseVideo(), 500)
      return
    }
    const st = p.getPlayerState()
    if (now.isPaused && st === YTState.PLAYING) p.pauseVideo()
    if (!now.isPaused && (st === YTState.PAUSED || st === YTState.CUED)) p.playVideo()
  }, [ready, now?.track.id, now?.isPaused, now?.track.source])

  // --- raport postępu co 5 s ---
  useEffect(() => {
    const t = window.setInterval(sendProgress, 5000)
    return () => window.clearInterval(t)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  const isYt = now?.track.source === 'youTube'
  return (
    <div className="card">
      <div className="row" style={{ justifyContent: 'space-between' }}>
        <b>🔊 Ten telefon gra</b>
        <span className="small muted">
          {wakeLock === 'on' ? '☀️ ekran nie zgaśnie' : wakeLock === 'unsupported' ? '⚠️ wyłącz wygaszanie ekranu ręcznie' : '⚠️ ekran może zgasnąć'}
        </span>
      </div>
      <div className="player-box" ref={box} style={{ marginTop: 8, display: isYt ? 'block' : 'none' }} />
      {!isYt && now && <p className="muted small">Gra Spotify – dźwięk idzie z aplikacji Spotify na tym telefonie.</p>}
      {!now && <p className="muted small">Nic nie gra. Wciśnij ▶ Start, gdy w kolejce są utwory.</p>}
      <p className="muted small" style={{ marginBottom: 0 }}>
        Połącz telefon z głośnikiem BT w ustawieniach systemu. Nie zamykaj tej karty – YouTube nie gra w tle.
      </p>
    </div>
  )
}
