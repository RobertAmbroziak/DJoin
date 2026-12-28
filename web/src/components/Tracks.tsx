import { useEffect, useState } from 'react'
import { api, fmtTime, type NowPlaying, type Track } from '../api'
import type { Progress } from '../useParty'

export function SourceBadge({ source }: { source: string }) {
  return source === 'spotify' ? <span className="badge sp">Spotify</span> : <span className="badge yt">YouTube</span>
}

export function Thumb({ url }: { url?: string | null }) {
  return url ? <img src={url} alt="" loading="lazy" /> : <div className="noimg" />
}

export function VoteButtons({ code, track, onError }: { code: string; track: Track; onError: (m: string) => void }) {
  const vote = (v: number) => api.vote(code, track.id, track.myVote === v ? 0 : v).catch(e => onError(e.message))
  return (
    <div className="votes">
      <button className={`vote like ${track.myVote > 0 ? 'on' : ''}`} onClick={() => vote(1)} aria-label="Lubię">👍 {track.likes}</button>
      <button className={`vote hate ${track.myVote < 0 ? 'on' : ''}`} onClick={() => vote(-1)} aria-label="Nie lubię">👎 {track.hates}</button>
    </div>
  )
}

export function QueueRow({ code, track, index, total, isHost, meId, onError }: {
  code: string; track: Track; index: number; total: number; isHost: boolean; meId: string; onError: (m: string) => void
}) {
  const act = (p: Promise<unknown>) => p.catch(e => onError(e.message))
  const diff = track.fifoPosition >= 0 ? track.fifoPosition - index : 0
  return (
    <div className="track" style={{ flexWrap: 'wrap' }}>
      <div className="pos">{index + 1}</div>
      <Thumb url={track.thumbnailUrl} />
      <div className="info">
        <div className="t">{track.title}</div>
        <div className="a">
          <SourceBadge source={track.source} /> {track.artist}
        </div>
        <div className="a">
          od <b>{track.addedBy}</b> · {fmtTime(track.durationMs)}
          {track.playNext && <> · <span className="badge pin">NASTĘPNY</span></>}
          {diff > 0 && <span className="ok"> · ▲{diff}</span>}
          {diff < 0 && <span className="err"> · ▼{-diff}</span>}
        </div>
      </div>
      <VoteButtons code={code} track={track} onError={onError} />
      {(isHost || track.addedById === meId) && (
        <div className="hostctl" style={{ width: '100%', justifyContent: 'flex-end' }}>
          {isHost && <>
            <button className="small" disabled={index === 0 && track.playNext} onClick={() => act(api.move(code, track.id, -1))}>▲</button>
            <button className="small" disabled={index === total - 1} onClick={() => act(api.move(code, track.id, 1))}>▼</button>
            {!track.playNext && <button className="small" onClick={() => act(api.playNext(code, track.id))}>⏭ Zagraj następny</button>}
          </>}
          <button className="small danger" onClick={() => confirm(`Usunąć „${track.title}”?`) && act(api.remove(code, track.id))}>✕</button>
        </div>
      )}
    </div>
  )
}

/** Szacowana pozycja odtwarzania (z ostatniego raportu postępu). */
export function usePosition(now: NowPlaying | null | undefined, progress: Progress | null) {
  const [, setTick] = useState(0)
  useEffect(() => {
    const t = window.setInterval(() => setTick(x => x + 1), 1000)
    return () => window.clearInterval(t)
  }, [])
  if (!now) return { pos: 0, dur: 0 }
  const dur = (progress?.itemId === now.track.id && progress.durationMs) || now.track.durationMs || 0
  let pos: number
  if (progress && progress.itemId === now.track.id && (!now.positionAt || progress.receivedAt >= Date.parse(now.positionAt))) {
    pos = progress.positionMs + (progress.isPlaying && !now.isPaused ? Date.now() - progress.receivedAt : 0)
  } else {
    pos = (now.positionMs ?? 0) + (!now.isPaused && now.positionAt ? Date.now() - Date.parse(now.positionAt) : 0)
  }
  return { pos: dur ? Math.min(pos, dur) : pos, dur }
}

export function NowPlayingCard({ code, now, progress, onError, hideCover }: {
  code: string; now: NowPlaying; progress: Progress | null; onError: (m: string) => void; hideCover?: boolean
}) {
  const { pos, dur } = usePosition(now, progress)
  const t = now.track
  return (
    <div className="card now">
      <div className="small" style={{ opacity: .8, marginBottom: 6 }}>{now.isPaused ? '⏸ PAUZA' : '▶ TERAZ GRA'}</div>
      {!hideCover && t.thumbnailUrl && <img className="cover" src={t.thumbnailUrl} alt="" />}
      <h2 style={{ margin: '10px 0 2px' }}>{t.title}</h2>
      <div className="row wrap" style={{ opacity: .85 }}>
        <SourceBadge source={t.source} /> <span>{t.artist}</span> <span>· od <b>{t.addedBy}</b></span>
      </div>
      <div className="bar"><div style={{ width: dur ? `${(pos / dur) * 100}%` : '0%' }} /></div>
      <div className="row small" style={{ justifyContent: 'space-between', marginTop: 4 }}>
        <span>{fmtTime(pos)}</span>
        <VoteButtons code={code} track={t} onError={onError} />
        <span>{fmtTime(dur)}</span>
      </div>
    </div>
  )
}
