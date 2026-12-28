import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api, clearToken, getToken, rememberParty, setToken } from '../api'
import { useParty } from '../useParty'
import { NowPlayingCard, QueueRow, SourceBadge, Thumb } from '../components/Tracks'
import { HostPanel, SearchPanel, SharePanel } from '../components/Panels'
import HostPlayer from '../components/HostPlayer'

type Tab = 'queue' | 'add' | 'history' | 'people'

export default function Party() {
  const code = (useParams().code ?? '').toUpperCase()
  const [hasToken, setHasToken] = useState(!!getToken(code))
  return hasToken ? <PartyView code={code} onLeave={() => { clearToken(code); setHasToken(false) }} />
    : <JoinForm code={code} onJoined={() => setHasToken(true)} />
}

function JoinForm({ code, onJoined }: { code: string; onJoined: () => void }) {
  const [info, setInfo] = useState<{ name: string; ended: boolean } | null>(null)
  const [error, setError] = useState('')
  const [nick, setNick] = useState(localStorage.getItem('dj:nick') ?? '')
  const [busy, setBusy] = useState(false)

  useEffect(() => { api.info(code).then(setInfo).catch(e => setError(e.message)) }, [code])

  const join = async (e: React.FormEvent) => {
    e.preventDefault()
    setBusy(true)
    try {
      const r = await api.join(code, nick)
      localStorage.setItem('dj:nick', nick)
      setToken(code, r.token)
      rememberParty(code, info?.name ?? code)
      onJoined()
    } catch (err) { setError((err as Error).message) } finally { setBusy(false) }
  }

  return (
    <div className="page">
      <div className="topbar"><Link to="/"><button className="icon">←</button></Link></div>
      <form className="card stack" onSubmit={join} style={{ marginTop: 40 }}>
        <div className="center">
          <div style={{ fontSize: 48 }}>🎉</div>
          <h1>{info?.name ?? '…'}</h1>
          <p className="muted">Kod: <b>{code}</b></p>
        </div>
        {error && <div className="err center">{error}</div>}
        {info?.ended ? <p className="center">Ta impreza już się skończyła.</p> : info && (
          <>
            <label>Twoja ksywka</label>
            <input autoFocus value={nick} onChange={e => setNick(e.target.value)} maxLength={40} placeholder="np. Kasia" />
            <button className="primary big" disabled={busy || !nick.trim()}>Wchodzę!</button>
          </>
        )}
      </form>
    </div>
  )
}

function PartyView({ code, onLeave }: { code: string; onLeave: () => void }) {
  const { state, error, toasts, toast, progress, connected } = useParty(code)
  const [tab, setTab] = useState<Tab>('queue')
  const [playerMode, setPlayerModeState] = useState(localStorage.getItem(`dj:player:${code}`) === '1')
  const [params, setParams] = useSearchParams()
  const nav = useNavigate()
  const onError = (m: string) => toast(m, 'error')

  const setPlayerMode = (v: boolean) => {
    localStorage.setItem(`dj:player:${code}`, v ? '1' : '0')
    setPlayerModeState(v)
  }

  // powrót z logowania Spotify
  useEffect(() => {
    const sp = params.get('spotify')
    if (sp) {
      toast(sp === 'ok' ? 'Spotify połączone ✔ Wybierz urządzenie w panelu hosta.' : 'Nie udało się połączyć Spotify.', sp === 'ok' ? 'info' : 'error')
      params.delete('spotify')
      setParams(params, { replace: true })
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => { if (state) rememberParty(state.code, state.name) }, [state?.name])

  if (error?.status === 401 || error?.status === 404) {
    return (
      <div className="page center" style={{ marginTop: 60 }}>
        <p>{error.message}</p>
        <button className="primary" onClick={onLeave}>Dołącz ponownie</button>
      </div>
    )
  }
  if (!state) return <div className="page center muted" style={{ marginTop: 60 }}>Ładowanie…</div>

  const showPlayer = state.isHost && playerMode && !state.ended

  return (
    <div className="page">
      <div className="toasts">{toasts.map(t => <div key={t.id} className={`toast ${t.kind}`}>{t.message}</div>)}</div>

      <div className="topbar">
        <Link to="/"><button className="icon">←</button></Link>
        <div className="title">
          <b>{state.name}</b>
          <span className="small muted"><span className={`dot ${connected ? 'on' : ''}`} /> {state.code} · {state.participants.length} os. · {state.myNickname}</span>
        </div>
        {state.isHost && <span className="badge host">HOST</span>}
      </div>

      {state.ended && (
        <div className="card center">
          <p>🏁 Impreza zakończona</p>
          <button className="primary" onClick={() => nav(`/p/${code}/summary`)}>Zobacz podsumowanie</button>
        </div>
      )}

      {/* odtwarzacz musi być zawsze zamontowany na telefonie hosta – niezależnie od zakładki */}
      {showPlayer && <HostPlayer code={code} now={state.nowPlaying} onError={onError} />}

      {tab === 'queue' && (
        <>
          {state.nowPlaying
            ? <NowPlayingCard code={code} now={state.nowPlaying} progress={progress} onError={onError}
                hideCover={showPlayer && state.nowPlaying.track.source === 'youTube'} />
            : !state.ended && <div className="card center muted">Nic teraz nie gra{state.isHost ? '' : ' – host wkrótce wystartuje'} 🎧</div>}

          {state.isHost && !state.ended && (
            <HostPanel state={state} playerMode={playerMode} setPlayerMode={setPlayerMode} onError={onError} toast={toast} />
          )}

          <h2>Kolejka ({state.queue.length})</h2>
          {state.queue.length === 0 && (
            <div className="card center">
              <p className="muted">Pusto! Dodaj coś do grania.</p>
              {!state.ended && <button className="primary" onClick={() => setTab('add')}>➕ Dodaj utwór</button>}
            </div>
          )}
          {state.queue.map((t, i) => (
            <QueueRow key={t.id} code={code} track={t} index={i} total={state.queue.length}
              isHost={state.isHost && !state.ended} meId={state.meId} onError={onError} />
          ))}
        </>
      )}

      {tab === 'add' && (state.ended
        ? <p className="muted center">Impreza zakończona.</p>
        : <SearchPanel state={state} onError={onError} onAdded={m => toast(m)} />)}

      {tab === 'history' && (
        <>
          <div className="row" style={{ justifyContent: 'space-between' }}>
            <h2>Zagrane</h2>
            <Link to={`/p/${code}/summary`}><button className="small">📊 Podsumowanie</button></Link>
          </div>
          {state.history.length === 0 && <p className="muted">Jeszcze nic nie zagrało.</p>}
          {state.history.map(h => (
            <div className="track" key={h.id} style={{ opacity: h.status === 'skipped' ? .6 : 1 }}>
              <Thumb url={h.thumbnailUrl} />
              <div className="info">
                <div className="t">{h.title}</div>
                <div className="a"><SourceBadge source={h.source} /> od {h.addedBy}{h.status === 'skipped' && ' · pominięty'}</div>
              </div>
              <span className="small">👍 {h.likes} 👎 {h.hates}</span>
            </div>
          ))}
        </>
      )}

      {tab === 'people' && <SharePanel state={state} onError={onError} toast={toast} />}

      <nav className="tabs">
        <button className={tab === 'queue' ? 'active' : ''} onClick={() => setTab('queue')}><span>🎶</span>Kolejka</button>
        <button className={tab === 'add' ? 'active' : ''} onClick={() => setTab('add')}><span>➕</span>Dodaj</button>
        <button className={tab === 'history' ? 'active' : ''} onClick={() => setTab('history')}><span>🕘</span>Historia</button>
        <button className={tab === 'people' ? 'active' : ''} onClick={() => setTab('people')}><span>👥</span>Zaproś</button>
      </nav>
    </div>
  )
}

