import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api, getPin, getRecent, rememberParty, setPin, setToken } from '../api'

export default function Home() {
  const nav = useNavigate()
  const [code, setCode] = useState('')
  const [status, setStatus] = useState<{ pinSet: boolean; youTube: boolean; spotify: boolean } | null>(null)
  const [name, setName] = useState('Impreza')
  const [nick, setNick] = useState(localStorage.getItem('dj:nick') ?? '')
  const [pin, setPinState] = useState(getPin())
  const [creating, setCreating] = useState(false)
  const [error, setError] = useState('')
  const recent = getRecent()

  useEffect(() => { api.setupStatus().then(setStatus).catch(() => {}) }, [])

  const join = (e: React.FormEvent) => {
    e.preventDefault()
    const c = code.trim().toUpperCase()
    if (c) nav(`/p/${c}`)
  }

  const create = async (e: React.FormEvent) => {
    e.preventDefault()
    setError('')
    setCreating(true)
    try {
      setPin(pin)
      localStorage.setItem('dj:nick', nick)
      const r = await api.createSession(name, nick || 'DJ')
      setToken(r.code, r.token)
      rememberParty(r.code, name)
      nav(`/p/${r.code}`)
    } catch (err) {
      setError((err as Error).message)
    } finally {
      setCreating(false)
    }
  }

  return (
    <div className="page">
      <div className="center" style={{ marginTop: 24 }}>
        <img src="/icons/icon-192.png" width={72} height={72} style={{ borderRadius: 18 }} alt="" />
        <h1>DJoin</h1>
        <p className="muted">Wspólna kolejka muzyki na imprezę – YouTube + Spotify</p>
      </div>

      <form className="card stack" onSubmit={join}>
        <h2 style={{ marginTop: 0 }}>Dołącz do imprezy</h2>
        <input placeholder="Kod imprezy, np. K7M2QX" value={code} onChange={e => setCode(e.target.value)}
          autoCapitalize="characters" style={{ textTransform: 'uppercase', letterSpacing: 2 }} />
        <button className="primary big" disabled={!code.trim()}>Dołącz</button>
      </form>

      {recent.length > 0 && (
        <div className="card">
          <h3 style={{ marginTop: 0 }}>Ostatnie imprezy</h3>
          {recent.map(r => (
            <div key={r.code} className="row" style={{ padding: '6px 0' }}>
              <div className="grow"><b>{r.name}</b> <span className="muted small">{r.code}</span></div>
              <Link to={`/p/${r.code}`}><button className="small">Otwórz</button></Link>
            </div>
          ))}
        </div>
      )}

      <form className="card stack" onSubmit={create}>
        <h2 style={{ marginTop: 0 }}>Załóż imprezę (host z głośnikiem)</h2>
        {status && !status.pinSet ? (
          <p>Najpierw skonfiguruj aplikację: <Link to="/setup">Ustawienia →</Link></p>
        ) : (
          <>
            <div>
              <label>Nazwa imprezy</label>
              <input value={name} onChange={e => setName(e.target.value)} maxLength={200} />
            </div>
            <div>
              <label>Twoja ksywka</label>
              <input value={nick} onChange={e => setNick(e.target.value)} maxLength={40} placeholder="DJ" />
            </div>
            <div>
              <label>PIN administratora</label>
              <input type="password" inputMode="numeric" value={pin} onChange={e => setPinState(e.target.value)} />
            </div>
            {error && <div className="err">{error}</div>}
            <button className="primary big" disabled={creating || !pin}>Załóż imprezę</button>
            {status && (!status.youTube || !status.spotify) && (
              <p className="muted small">
                {!status.youTube && 'Wyszukiwanie YouTube wyłączone (działają linki). '}
                {!status.spotify && 'Spotify nie skonfigurowany. '}
                <Link to="/setup">Ustawienia</Link>
              </p>
            )}
          </>
        )}
      </form>

      <p className="center"><Link to="/setup">Ustawienia aplikacji</Link></p>
    </div>
  )
}

