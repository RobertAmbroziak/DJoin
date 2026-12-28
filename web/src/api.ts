export type Source = 'youTube' | 'spotify'
export type QueueStatus = 'queued' | 'playing' | 'played' | 'skipped' | 'removed'

export interface Track {
  id: string
  source: Source
  externalId: string
  title: string
  artist?: string | null
  thumbnailUrl?: string | null
  durationMs?: number | null
  addedById: string
  addedBy: string
  likes: number
  hates: number
  myVote: number
  playNext: boolean
  adminOffset: number
  fifoPosition: number
}

export interface NowPlaying {
  track: Track
  positionMs?: number | null
  positionAt?: string | null
  isPaused: boolean
}

export interface HistoryItem {
  id: string
  source: Source
  title: string
  artist?: string | null
  thumbnailUrl?: string | null
  addedBy: string
  likes: number
  hates: number
  status: QueueStatus
  finishedAt?: string | null
}

export interface SessionState {
  code: string
  name: string
  ended: boolean
  started: boolean
  maxDrop: number
  meId: string
  myNickname: string
  isHost: boolean
  nowPlaying?: NowPlaying | null
  queue: Track[]
  history: HistoryItem[]
  participants: { id: string; nickname: string; isHost: boolean }[]
  spotifyConnected: boolean
  spotifyDeviceName?: string | null
  youTubeSearchEnabled: boolean
  spotifyEnabled: boolean
}

export interface SearchResult {
  source: Source
  externalId: string
  title: string
  artist?: string | null
  thumbnailUrl?: string | null
  durationMs?: number | null
}

export interface Settings {
  youTubeApiKeySet: boolean
  youTubeApiKeyHint?: string | null
  spotifyClientId?: string | null
  spotifyClientSecretSet: boolean
  publicBaseUrl?: string | null
  spotifyRedirectUri: string
  effectiveBaseUrl: string
  /** Adres ustalony w konfiguracji serwera – nie edytuje się go w Ustawieniach. */
  baseUrlFixed: boolean
}

export interface SummaryTrack {
  title: string
  artist?: string | null
  source: Source
  addedBy: string
  likes: number
  hates: number
  status: QueueStatus
}

export interface Summary {
  name: string
  createdAt: string
  endedAt?: string | null
  participants: number
  tracksPlayed: number
  tracksSkipped: number
  totalLikes: number
  totalHates: number
  youTubeCount: number
  spotifyCount: number
  playedMs: number
  topTracks: SummaryTrack[]
  mostHated: SummaryTrack[]
  people: { nickname: string; added: number; likesReceived: number; hatesReceived: number; votesGiven: number }[]
  allTracks: SummaryTrack[]
}

export interface Device { id: string; name: string; type: string; isActive: boolean }

// ---------------- lokalne dane ----------------

const tokenKey = (code: string) => `dj:token:${code.toUpperCase()}`
export const getToken = (code: string) => localStorage.getItem(tokenKey(code))
export const setToken = (code: string, token: string) => localStorage.setItem(tokenKey(code), token)
export const clearToken = (code: string) => localStorage.removeItem(tokenKey(code))

export const getPin = () => localStorage.getItem('dj:pin') ?? ''
export const setPin = (pin: string) => localStorage.setItem('dj:pin', pin)

export interface RecentParty { code: string; name: string; at: number }
export function getRecent(): RecentParty[] {
  try { return JSON.parse(localStorage.getItem('dj:recent') ?? '[]') } catch { return [] }
}
export function rememberParty(code: string, name: string) {
  const list = getRecent().filter(r => r.code !== code)
  list.unshift({ code, name, at: Date.now() })
  localStorage.setItem('dj:recent', JSON.stringify(list.slice(0, 10)))
}

// ---------------- HTTP ----------------

/** Adres API, gdy frontend działa pod inną domeną; pusty = ten sam adres. */
export const API_BASE = (import.meta.env.VITE_API_BASE_URL ?? '').replace(/\/+$/, '')

export class ApiError extends Error {
  constructor(message: string, public status: number) { super(message) }
}

async function call<T>(method: string, url: string, body?: unknown, headers: Record<string, string> = {}): Promise<T> {
  const res = await fetch(API_BASE + url, {
    method,
    headers: { ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}), ...headers },
    body: body !== undefined ? JSON.stringify(body) : undefined
  })
  const text = await res.text()
  const data = text ? (() => { try { return JSON.parse(text) } catch { return text } })() : undefined
  if (!res.ok) {
    const msg = (data && typeof data === 'object' && 'error' in data && data.error) || (typeof data === 'string' && data) || `Błąd ${res.status}`
    throw new ApiError(String(msg), res.status)
  }
  return data as T
}

const admin = () => ({ 'X-Admin-Pin': getPin() })
const party = (code: string) => ({ 'X-Participant-Token': getToken(code) ?? '' })
const p = (code: string) => `/api/sessions/${encodeURIComponent(code.toUpperCase())}`

export const api = {
  // ustawienia
  setupStatus: () => call<{ pinSet: boolean; setupCodeRequired: boolean; youTube: boolean; spotify: boolean }>('GET', '/api/setup/status'),
  setAdminPin: (pin: string, opts: { currentPin?: string; setupCode?: string } = {}) => call('POST', '/api/setup/pin', { pin, ...opts }),
  verifyPin: (pin: string) => call('POST', '/api/setup/verify', { pin }),
  getSettings: () => call<Settings>('GET', '/api/setup/settings', undefined, admin()),
  saveSettings: (s: { youTubeApiKey?: string; spotifyClientId?: string; spotifyClientSecret?: string; publicBaseUrl?: string }) =>
    call('PUT', '/api/setup/settings', s, admin()),
  testYouTube: () => call<{ message: string }>('POST', '/api/setup/test/youtube', undefined, admin()),
  testSpotify: () => call<{ message: string }>('POST', '/api/setup/test/spotify', undefined, admin()),

  // sesje
  createSession: (name: string, nickname: string) =>
    call<{ code: string; token: string }>('POST', '/api/sessions', { name, nickname }, admin()),
  info: (code: string) => call<{ name: string; code: string; ended: boolean }>('GET', `${p(code)}/info`),
  join: (code: string, nickname: string) => call<{ code: string; token: string }>('POST', `${p(code)}/join`, { nickname }),
  state: (code: string) => call<SessionState>('GET', `${p(code)}/state`, undefined, party(code)),
  summary: (code: string) => call<Summary>('GET', `${p(code)}/summary`, undefined, party(code)),

  // kolejka
  search: (code: string, source: 'youtube' | 'spotify', q: string) =>
    call<SearchResult[]>('GET', `${p(code)}/search?source=${source}&q=${encodeURIComponent(q)}`, undefined, party(code)),
  add: (code: string, t: SearchResult) => call('POST', `${p(code)}/queue`, t, party(code)),
  vote: (code: string, id: string, value: number) => call('POST', `${p(code)}/queue/${id}/vote`, { value }, party(code)),
  remove: (code: string, id: string) => call('DELETE', `${p(code)}/queue/${id}`, undefined, party(code)),
  move: (code: string, id: string, delta: number) => call('POST', `${p(code)}/queue/${id}/move`, { delta }, party(code)),
  playNext: (code: string, id: string) => call('POST', `${p(code)}/queue/${id}/playnext`, undefined, party(code)),

  // odtwarzanie
  player: (code: string, action: 'start' | 'pause' | 'resume' | 'next' | 'end') =>
    call('POST', `${p(code)}/player/${action}`, undefined, party(code)),
  progress: (code: string, body: { itemId: string; positionMs: number; durationMs?: number; isPlaying: boolean }) =>
    call('POST', `${p(code)}/player/progress`, body, party(code)),
  ended: (code: string, itemId: string, error?: string) =>
    call('POST', `${p(code)}/player/ended`, { itemId, error }, party(code)),
  setMaxDrop: (code: string, maxDrop: number) => call('PUT', `${p(code)}/settings`, { maxDrop }, party(code)),

  // spotify
  spotifyLoginUrl: (code: string) => call<{ url: string }>('GET', `${p(code)}/spotify/login-url`, undefined, party(code)),
  spotifyDevices: (code: string) => call<Device[]>('GET', `${p(code)}/spotify/devices`, undefined, party(code)),
  spotifyDevice: (code: string, deviceId: string, name?: string) =>
    call('PUT', `${p(code)}/spotify/device`, { deviceId, name }, party(code)),
  spotifyDisconnect: (code: string) => call('POST', `${p(code)}/spotify/disconnect`, undefined, party(code)),

  // push
  vapid: () => call<{ publicKey: string }>('GET', '/api/push/vapid'),
  pushSubscribe: (code: string, sub: PushSubscriptionJSON) =>
    call('POST', `${p(code)}/push`, { endpoint: sub.endpoint, keys: { p256dh: sub.keys?.p256dh, auth: sub.keys?.auth } }, party(code)),
  pushUnsubscribe: (code: string, endpoint: string) =>
    call('DELETE', `${p(code)}/push?endpoint=${encodeURIComponent(endpoint)}`, undefined, party(code))
}

export function fmtTime(ms?: number | null) {
  if (ms == null || ms < 0 || !isFinite(ms)) return '–:––'
  const s = Math.floor(ms / 1000)
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}

