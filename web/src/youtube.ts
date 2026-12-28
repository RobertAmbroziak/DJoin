// Minimalne typy + loader YouTube IFrame Player API
export interface YTPlayer {
  loadVideoById(id: string): void
  playVideo(): void
  pauseVideo(): void
  stopVideo(): void
  getCurrentTime(): number
  getDuration(): number
  getPlayerState(): number
  getVideoData?(): { video_id: string }
  destroy(): void
}

export const YTState = { UNSTARTED: -1, ENDED: 0, PLAYING: 1, PAUSED: 2, BUFFERING: 3, CUED: 5 } as const

interface YTNamespace {
  Player: new (el: HTMLElement | string, opts: {
    width?: string | number; height?: string | number; videoId?: string
    playerVars?: Record<string, string | number>
    events?: {
      onReady?: (e: { target: YTPlayer }) => void
      onStateChange?: (e: { data: number; target: YTPlayer }) => void
      onError?: (e: { data: number }) => void
    }
  }) => YTPlayer
}

declare global {
  interface Window { YT?: YTNamespace; onYouTubeIframeAPIReady?: () => void }
}

let loading: Promise<YTNamespace> | null = null

export function loadYouTube(): Promise<YTNamespace> {
  if (window.YT?.Player) return Promise.resolve(window.YT)
  if (loading) return loading
  loading = new Promise(resolve => {
    window.onYouTubeIframeAPIReady = () => resolve(window.YT!)
    const s = document.createElement('script')
    s.src = 'https://www.youtube.com/iframe_api'
    document.head.appendChild(s)
  })
  return loading
}

export const ytErrorText: Record<number, string> = {
  2: 'nieprawidłowy film',
  5: 'błąd odtwarzacza HTML5',
  100: 'film usunięty lub prywatny',
  101: 'właściciel zablokował osadzanie',
  150: 'właściciel zablokował osadzanie'
}
