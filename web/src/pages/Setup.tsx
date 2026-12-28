import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, getPin, setPin, type Settings } from '../api'

/** Konfiguracja kont / kluczy API – wpisywana w aplikacji, przechowywana zaszyfrowana na serwerze. */
export default function Setup() {
  const [pinSet, setPinSet] = useState<boolean | null>(null)
  const [authed, setAuthed] = useState(false)
  const [pin, setPinInput] = useState(getPin())
  const [newPin, setNewPin] = useState('')
  const [codeRequired, setCodeRequired] = useState(false)
  const [setupCode, setSetupCode] = useState('')
  const [settings, setSettings] = useState<Settings | null>(null)
  const [ytKey, setYtKey] = useState('')
  const [spId, setSpId] = useState('')
  const [spSecret, setSpSecret] = useState('')
  const [baseUrl, setBaseUrl] = useState('')
  const [msg, setMsg] = useState<{ text: string; ok: boolean } | null>(null)
  const [busy, setBusy] = useState(false)

  const load = async () => {
    const s = await api.getSettings()
    setSettings(s)
    setSpId(s.spotifyClientId ?? '')
    setBaseUrl(s.publicBaseUrl ?? '')
    setAuthed(true)
  }

  useEffect(() => {
    api.setupStatus().then(async st => {
      setPinSet(st.pinSet)
      setCodeRequired(st.setupCodeRequired)
      if (st.pinSet && getPin()) await load().catch(() => {})
    })
  }, [])

  const run = async (fn: () => Promise<unknown>, okText?: string) => {
    setBusy(true)
    setMsg(null)
    try {
      const r = await fn()
      const text = okText ?? (r && typeof r === 'object' && 'message' in r ? String(r.message) : 'OK')
      setMsg({ text, ok: true })
    } catch (e) {
      setMsg({ text: (e as Error).message, ok: false })
    } finally {
      setBusy(false)
    }
  }

  const createPin = () => run(async () => {
    if (newPin.trim().length < 6) throw new Error('PIN musi mieć min. 6 znaków.')
    await api.setAdminPin(newPin, { setupCode: setupCode || undefined })
    setPin(newPin.trim())
    setPinSet(true)
    await load()
  }, 'PIN ustawiony')

  const login = () => run(async () => {
    await api.verifyPin(pin)
    setPin(pin)
    await load()
  }, 'Zalogowano')

  const save = () => run(async () => {
    await api.saveSettings({
      youTubeApiKey: ytKey || undefined,
      spotifyClientId: spId !== (settings?.spotifyClientId ?? '') ? spId : undefined,
      spotifyClientSecret: spSecret || undefined,
      publicBaseUrl: baseUrl !== (settings?.publicBaseUrl ?? '') ? baseUrl : undefined
    })
    setYtKey('')
    setSpSecret('')
    await load()
  }, 'Zapisano')

  const clear = (field: 'youTubeApiKey' | 'spotifyClientSecret') => run(async () => {
    await api.saveSettings({ [field]: '' })
    await load()
  }, 'Usunięto')

  const changePin = () => run(async () => {
    if (newPin.trim().length < 6) throw new Error('PIN musi mieć min. 6 znaków.')
    await api.setAdminPin(newPin, { currentPin: getPin() })
    setPin(newPin.trim())
    setNewPin('')
  }, 'PIN zmieniony')

  return (
    <div className="page">
      <div className="topbar"><Link to="/"><button className="icon">&larr;</button></Link><div className="title"><b>Ustawienia</b></div></div>

      {msg && <div className={`card ${msg.ok ? 'ok' : 'err'}`}>{msg.text}</div>}

      {pinSet === false && (
        <div className="card stack">
          <h2 style={{ marginTop: 0 }}>Pierwsze uruchomienie</h2>
          <p className="muted">Ustaw PIN administratora. Będzie potrzebny do zmiany ustawień i zakładania imprez.</p>
          {codeRequired && (
            <>
              <p className="muted small">Kod instalacyjny to wartość <code>SETUP_CODE</code> z pliku <code>.env</code> na serwerze.</p>
              <input type="password" autoComplete="off" placeholder="Kod instalacyjny" value={setupCode} onChange={e => setSetupCode(e.target.value)} />
            </>
          )}
          <input type="password" inputMode="numeric" placeholder="Nowy PIN (min. 6 znaków)" value={newPin} onChange={e => setNewPin(e.target.value)} />
          <button className="primary" onClick={createPin} disabled={busy}>Ustaw PIN</button>
        </div>
      )}

      {pinSet && !authed && (
        <div className="card stack">
          <h2 style={{ marginTop: 0 }}>Podaj PIN administratora</h2>
          <input type="password" inputMode="numeric" value={pin} onChange={e => setPinInput(e.target.value)} />
          <button className="primary" onClick={login} disabled={busy}>Dalej</button>
        </div>
      )}

      {authed && settings && (
        <>
          <div className="card stack">
            <h2 style={{ marginTop: 0 }}><span className="badge yt">YouTube</span> Klucz API (wyszukiwarka)</h2>
            <p className="muted small">
              Opcjonalny – bez niego goście mogą wklejać linki do YouTube. Limit darmowy ~ 100 wyszukiwań dziennie.
            </p>
            <ol className="help">
              <li>Wejdź na <a href="https://console.cloud.google.com/" target="_blank" rel="noreferrer">console.cloud.google.com</a> (Twoje konto Google) i utwórz projekt.</li>
              <li><i>APIs &amp; Services → Library</i> → włącz <b>YouTube Data API v3</b>.</li>
              <li><i>Credentials → Create credentials → API key</i>, skopiuj klucz tutaj.</li>
            </ol>
            <div className="muted small">Stan: {settings.youTubeApiKeySet ? <span className="ok">ustawiony ({settings.youTubeApiKeyHint})</span> : 'brak'}</div>
            <input placeholder={settings.youTubeApiKeySet ? 'Wpisz, aby zmienić' : 'AIza...'} value={ytKey} onChange={e => setYtKey(e.target.value)} />
            <div className="row wrap">
              <button onClick={save} className="primary" disabled={busy}>Zapisz</button>
              <button onClick={() => run(api.testYouTube)} disabled={busy || !settings.youTubeApiKeySet}>Testuj</button>
              {settings.youTubeApiKeySet && <button className="danger" onClick={() => clear('youTubeApiKey')} disabled={busy}>Usuń</button>}
            </div>
          </div>

          <div className="card stack">
            <h2 style={{ marginTop: 0 }}><span className="badge sp">Spotify</span> Aplikacja Spotify</h2>
            <p className="muted small">
              Wyszukiwanie działa dla wszystkich; odtwarzanie idzie przez aplikację Spotify na telefonie hosta (wymaga Premium).
            </p>
            <ol className="help">
              <li>Wejdź na <a href="https://developer.spotify.com/dashboard" target="_blank" rel="noreferrer">developer.spotify.com/dashboard</a> i zaloguj się swoim kontem Spotify.</li>
              <li><i>Create app</i> → zaznacz <b>Web API</b>.</li>
              <li>W polu <b>Redirect URI</b> wklej dokładnie:<code className="box">{settings.spotifyRedirectUri}</code></li>
              <li>Skopiuj <b>Client ID</b> i <b>Client secret</b> (Settings) tutaj.</li>
              <li>W <i>User Management</i> dodaj e-mail konta Spotify, które będzie hostem (tryb deweloperski).</li>
            </ol>
            <label>Client ID</label>
            <input value={spId} onChange={e => setSpId(e.target.value)} placeholder="32 znaki" />
            <label>Client secret {settings.spotifyClientSecretSet && <span className="ok">(ustawiony)</span>}</label>
            <input type="password" value={spSecret} onChange={e => setSpSecret(e.target.value)} placeholder={settings.spotifyClientSecretSet ? 'Wpisz, aby zmienić' : ''} />
            <div className="row wrap">
              <button onClick={save} className="primary" disabled={busy}>Zapisz</button>
              <button onClick={() => run(api.testSpotify)} disabled={busy || !settings.spotifyClientSecretSet}>Testuj</button>
              {settings.spotifyClientSecretSet && <button className="danger" onClick={() => clear('spotifyClientSecret')} disabled={busy}>Usuń secret</button>}
            </div>
          </div>

          {!settings.baseUrlFixed && <div className="card stack">
            <h2 style={{ marginTop: 0 }}>Publiczny adres aplikacji</h2>
            <p className="muted small">
              Zostaw puste, jeśli aplikacja działa pod jednym adresem. Ustaw, gdy jest za tunelem/proxy
              (np. <code>https://djoin.azurewebsites.net</code>) – od tego zależy Redirect URI Spotify.
              Teraz używany: <b>{settings.effectiveBaseUrl}</b>
            </p>
            <input value={baseUrl} onChange={e => setBaseUrl(e.target.value)} placeholder="https://..." />
            <button onClick={save} disabled={busy}>Zapisz</button>
          </div>}

          <div className="card stack">
            <h2 style={{ marginTop: 0 }}>Zmień PIN</h2>
            <input type="password" inputMode="numeric" placeholder="Nowy PIN" value={newPin} onChange={e => setNewPin(e.target.value)} />
            <button onClick={changePin} disabled={busy}>Zmień PIN</button>
          </div>
        </>
      )}
    </div>
  )
}
