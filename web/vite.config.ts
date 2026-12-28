import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { VitePWA } from 'vite-plugin-pwa'

const backend = 'http://127.0.0.1:5080'

export default defineConfig({
  plugins: [
    react(),
    VitePWA({
      strategies: 'injectManifest',
      srcDir: 'src',
      filename: 'sw.ts',
      registerType: 'autoUpdate',
      injectRegister: 'auto',
      manifest: {
        name: 'DJoin',
        short_name: 'DJoin',
        description: 'Wspólna playlista na imprezę – YouTube + Spotify',
        lang: 'pl',
        theme_color: '#1f2320',
        background_color: '#1f2320',
        display: 'standalone',
        start_url: '/',
        icons: [
          { src: '/icons/icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: '/icons/icon-512.png', sizes: '512x512', type: 'image/png' },
          { src: '/icons/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' }
        ]
      },
      injectManifest: { globPatterns: ['**/*.{js,css,html,png,svg}'] }
    })
  ],
  build: {
    // produkcyjny build trafia do backendu – jedna aplikacja do wdrożenia
    outDir: '../server/DJoin.Api/wwwroot',
    emptyOutDir: true
  },
  server: {
    host: true,
    port: 5173,
    proxy: {
      '/api': backend,
      '/hubs': { target: backend, ws: true }
    }
  }
})

