import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { api, type Summary, type SummaryTrack } from '../api'
import { SourceBadge } from '../components/Tracks'

export default function SummaryPage() {
  const code = (useParams().code ?? '').toUpperCase()
  const [s, setS] = useState<Summary | null>(null)
  const [error, setError] = useState('')

  useEffect(() => { api.summary(code).then(setS).catch(e => setError(e.message)) }, [code])

  if (error) return <div className="page center err" style={{ marginTop: 60 }}>{error}</div>
  if (!s) return <div className="page center muted" style={{ marginTop: 60 }}>Ładowanie…</div>

  const minutes = Math.round(s.playedMs / 60000)
  const best = s.people[0]

  return (
    <div className="page">
      <div className="topbar">
        <Link to={`/p/${code}`}><button className="icon">←</button></Link>
        <div className="title"><b>Podsumowanie: {s.name}</b>
          <span className="small muted">{new Date(s.createdAt).toLocaleString('pl-PL')}{s.endedAt && ` – ${new Date(s.endedAt).toLocaleTimeString('pl-PL')}`}</span>
        </div>
      </div>

      <div className="stats">
        <div className="stat"><b>{s.tracksPlayed}</b>zagranych</div>
        <div className="stat"><b>{minutes} min</b>muzyki</div>
        <div className="stat"><b>{s.participants}</b>osób</div>
        <div className="stat"><b>👍 {s.totalLikes}</b>lajków</div>
        <div className="stat"><b>👎 {s.totalHates}</b>hejtów</div>
        <div className="stat"><b>{s.tracksSkipped}</b>pominiętych</div>
        <div className="stat"><b>{s.youTubeCount} / {s.spotifyCount}</b>YouTube / Spotify</div>
      </div>

      {best && (best.likesReceived > 0 || best.added > 0) && (
        <div className="card now center">
          <div style={{ fontSize: 40 }}>🏆</div>
          <h2 style={{ margin: 4 }}>DJ imprezy: {best.nickname}</h2>
          <div className="small">{best.added} utworów · 👍 {best.likesReceived} · 👎 {best.hatesReceived}</div>
        </div>
      )}

      {s.topTracks.length > 0 && <><h2>🔥 Najlepsze utwory</h2><TrackList list={s.topTracks} /></>}
      {s.mostHated.length > 0 && <><h2>💀 Najbardziej hejtowane</h2><TrackList list={s.mostHated} /></>}

      <h2>👥 Ranking ekipy</h2>
      <div className="card">
        <table style={{ width: '100%', borderCollapse: 'collapse' }} className="small">
          <thead><tr className="muted"><th align="left">Osoba</th><th>Dodał(a)</th><th>👍</th><th>👎</th><th>Głosów</th></tr></thead>
          <tbody>
            {s.people.map(p => (
              <tr key={p.nickname} style={{ borderTop: '1px solid var(--line)' }}>
                <td style={{ padding: '6px 0' }}>{p.nickname}</td>
                <td align="center">{p.added}</td><td align="center">{p.likesReceived}</td>
                <td align="center">{p.hatesReceived}</td><td align="center">{p.votesGiven}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <h2>🎶 Wszystkie utwory ({s.allTracks.length})</h2>
      <TrackList list={s.allTracks} />
    </div>
  )
}

function TrackList({ list }: { list: SummaryTrack[] }) {
  return (
    <div className="card">
      {list.map((t, i) => (
        <div key={i} className="row" style={{ padding: '6px 0', borderTop: i ? '1px solid var(--line)' : 0 }}>
          <div className="grow">
            <div style={{ fontWeight: 600 }}>{t.title}</div>
            <div className="small muted"><SourceBadge source={t.source} /> {t.artist} · od {t.addedBy}
              {t.status === 'skipped' && ' · pominięty'}{t.status === 'queued' && ' · nie zdążył'}</div>
          </div>
          <span className="small">👍 {t.likes} 👎 {t.hates}</span>
        </div>
      ))}
    </div>
  )
}
