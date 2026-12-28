import { useEffect, useState } from 'react'
import { QRCodeSVG } from 'qrcode.react'
import { api, fmtTime, type Device, type SearchResult, type SessionState } from '../api'
import { disablePush, enablePush, isPushEnabled, pushSupported } from '../push'
import { SourceBadge, Thumb } from './Tracks'

// ---------------- wyszukiwarka ----------------

export function SearchPanel({ state, onError, onAdded }: { state: SessionState; onError: (m: string) => void; onAdded: (m: string) => void }) {
  const [source, setSource] = useState<'youtube' | 'spotify'>(state.spotifyEnabled && !state.youTubeSearchEnabled ? 'spotify' : 'youtube')
  const [q, setQ] = useState('')
  const [results, setResults] = useState<SearchResult[]>([])
  const [busy, setBusy] = useState(false)
  const [added, setAdded] = useState<Set<string>>(new Set())

  const search = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!q.trim()) return
    setBusy(true)
    try { setResults(await api.search(state.code, source, q)) }
    catch (err) { onError((err as Error).message); setResults([]) }
    finally { setBusy(false) }
  }

  const add = async (r: SearchResult) => {
    try {
      await api.add(state.code, r)
      setAdded(s => new Set(s).add(r.externalId))
      onAdded(`Dodano: ${r.title}`)
    } catch (err) { onError((err as Error).message) }
  }

  const inQueue = new Set([...state.queue.map(t => t.externalId), state.nowPlaying?.track.externalId])
  const ytHint = !state.youTubeSearchEnabled && source === 'youtube'

  return (
    <div>
      <div className="seg" style={{ margin: '8px 0' }}>
        <button className={source === 'youtube' ? 'active' : ''} onClick={() => setSource('youtube')}>YouTube</button>
        <button className={source === 'spotify' ? 'active' : ''} onClick={() => setSource('spotify')} disabled={!state.spotifyEnabled}>
          Spotify
        </button>
      </div>
      <form className="row" onSubmit={search}>
        <input className="grow" placeholder={ytHint ? 'Wklej link do YouTube…' : 'Wykonawca, tytuł albo link…'} value={q} onChange={e => setQ(e.target.value)} />
        <button className="primary" disabled={busy}>{busy ? '…' : '🔍'}</button>
      </form>
      {ytHint && <p className="muted small">Wyszukiwarka YouTube nie jest skonfigurowana – wklej link (Udostępnij → Kopiuj link w aplikacji YouTube).</p>}
      {source === 'spotify' && !state.spotifyConnected && (
        <p className="small" style={{ color: 'var(--warn)' }}>Host nie połączył jeszcze Spotify – utwory zagrają, gdy to zrobi.</p>
      )}
      {results.map(r => {
        const dup = inQueue.has(r.externalId) || added.has(r.externalId)
        return (
          <div className="track" key={r.externalId}>
            <Thumb url={r.thumbnailUrl} />
            <div className="info">
              <div className="t">{r.title}</div>
              <div className="a"><SourceBadge source={r.source} /> {r.artist} · {fmtTime(r.durationMs)}</div>
            </div>
            <button className={dup ? 'ghost' : 'primary'} disabled={dup} onClick={() => add(r)}>{dup ? '✓' : '+'}</button>
          </div>
        )
      })}
    </div>
  )
}

// ---------------- panel hosta ----------------

export function HostPanel({ state, playerMode, setPlayerMode, onError, toast }: {
  state: SessionState; playerMode: boolean; setPlayerMode: (v: boolean) => void; onError: (m: string) => void; toast: (m: string) => void
}) {
  const code = state.code
  const [devices, setDevices] = useState<Device[] | null>(null)
  const [maxDrop, setMaxDrop] = useState(state.maxDrop)
  const act = (p: Promise<unknown>) => p.catch(e => onError(e.message))
  const playing = !!state.nowPlaying && !state.nowPlaying.isPaused

  const connectSpotify = async () => {
    try { window.location.href = (await api.spotifyLoginUrl(code)).url }
    catch (e) { onError((e as Error).message) }
  }
  const loadDevices = async () => {
    try { setDevices(await api.spotifyDevices(code)) }
    catch (e) { onError((e as Error).message) }
  }

  return (
    <div className="card stack">
      <div className="row wrap">
        {!state.nowPlaying
          ? <button className="primary grow" onClick={() => act(api.player(code, 'start'))} disabled={state.queue.length === 0}>▶ Start</button>
          : playing
            ? <button className="grow" onClick={() => act(api.player(code, 'pause'))}>⏸ Pauza</button>
            : <button className="primary grow" onClick={() => act(api.player(code, 'resume'))}>▶ Wznów</button>}
        <button className="grow" onClick={() => act(api.player(code, 'next'))} disabled={!state.nowPlaying && state.queue.length === 0}>⏭ Następny</button>
      </div>

      <label className="row" style={{ margin: 0, color: 'var(--text)' }}>
        <input type="checkbox" checked={playerMode} onChange={e => setPlayerMode(e.target.checked)} style={{ width: 22, height: 22 }} />
        <span>Ten telefon jest odtwarzaczem (podłączony do głośnika)</span>
      </label>

      {state.spotifyEnabled && (
        <div className="stack" style={{ borderTop: '1px solid var(--line)', paddingTop: 8 }}>
          {!state.spotifyConnected ? (
            <button onClick={connectSpotify}><span className="badge sp">Spotify</span> Połącz moje konto Spotify</button>
          ) : (
            <>
              <div className="row">
                <div className="grow small"><span className="badge sp">Spotify</span> połączone · urządzenie: <b>{state.spotifyDeviceName ?? 'aktywne'}</b></div>
                <button className="small" onClick={loadDevices}>Urządzenia</button>
                <button className="small ghost" onClick={() => act(api.spotifyDisconnect(code))}>Rozłącz</button>
              </div>
              {devices && (
                devices.length === 0
                  ? <p className="small muted">Brak urządzeń – otwórz aplikację Spotify na telefonie i puść cokolwiek na chwilę, potem odśwież.</p>
                  : <select value={devices.find(d => d.name === state.spotifyDeviceName)?.id ?? ''} onChange={e => {
                      const d = devices.find(x => x.id === e.target.value)
                      act(api.spotifyDevice(code, e.target.value, d?.name)).then(() => toast(`Spotify gra na: ${d?.name ?? 'aktywnym urządzeniu'}`))
                    }}>
                      <option value="">(aktywne urządzenie)</option>
                      {devices.map(d => <option key={d.id} value={d.id}>{d.name} ({d.type}){d.isActive ? ' ✓' : ''}</option>)}
                    </select>
              )}
            </>
          )}
        </div>
      )}

      <div style={{ borderTop: '1px solid var(--line)', paddingTop: 8 }}>
        <label style={{ marginTop: 0 }}>Hejt może zepchnąć utwór najwyżej o <b>{maxDrop}</b> poz. (nigdy w nieskończoność)</label>
        <input type="range" min={0} max={10} value={maxDrop} onChange={e => setMaxDrop(+e.target.value)}
          onPointerUp={() => act(api.setMaxDrop(code, maxDrop))} onKeyUp={() => act(api.setMaxDrop(code, maxDrop))} style={{ padding: 0 }} />
      </div>

      <button className="danger" onClick={() => confirm('Zakończyć imprezę? Pokaże się podsumowanie.') && act(api.player(code, 'end'))}>🏁 Zakończ imprezę</button>
    </div>
  )
}

// ---------------- ekipa / udostępnianie / powiadomienia ----------------

export function SharePanel({ state, onError, toast }: { state: SessionState; onError: (m: string) => void; toast: (m: string) => void }) {
  const url = `${location.origin}/p/${state.code}`
  const [push, setPush] = useState(false)
  useEffect(() => { isPushEnabled().then(setPush) }, [])

  const share = async () => {
    if (navigator.share) await navigator.share({ title: state.name, text: `Dołącz do imprezy ${state.name} 🎶`, url }).catch(() => {})
    else { await navigator.clipboard.writeText(url); toast('Link skopiowany') }
  }
  const togglePush = async () => {
    try {
      if (push) { await disablePush(state.code); setPush(false) }
      else { await enablePush(state.code); setPush(true); toast('Powiadomienia włączone 🔔') }
    } catch (e) { onError((e as Error).message) }
  }

  return (
    <div>
      <div className="card center">
        <div className="qr"><QRCodeSVG value={url} size={200} /></div>
        <h1 style={{ letterSpacing: 4 }}>{state.code}</h1>
        <p className="muted small" style={{ wordBreak: 'break-all' }}>{url}</p>
        <button className="primary" onClick={share}>📤 Udostępnij link</button>
      </div>

      <div className="card stack">
        <b>🔔 Powiadomienia</b>
        <p className="muted small" style={{ margin: 0 }}>Dostaniesz powiadomienie, gdy kolejka się kończy – nawet przy zamkniętej aplikacji.
          {!pushSupported() && ' Na iPhonie najpierw dodaj aplikację do ekranu głównego.'}</p>
        <button onClick={togglePush}>{push ? 'Wyłącz powiadomienia' : 'Włącz powiadomienia'}</button>
      </div>

      <h2>Ekipa ({state.participants.length})</h2>
      <div className="card">
        {state.participants.map(p => (
          <div key={p.id} style={{ padding: '4px 0' }}>
            {p.nickname} {p.isHost && <span className="badge host">HOST</span>} {p.id === state.meId && <span className="muted small">(Ty)</span>}
          </div>
        ))}
      </div>
    </div>
  )
}
