import { defineConfig } from 'vitest/config'
import vue from '@vitejs/plugin-vue'
import tailwindcss from '@tailwindcss/vite'
import { VitePWA } from 'vite-plugin-pwa'
import { fileURLToPath, URL } from 'node:url'

const api = process.env.HCM_API_URL ?? 'http://localhost:5224'

export default defineConfig({
  plugins: [
    vue(),
    tailwindcss(),
    VitePWA({
      registerType: 'autoUpdate',
      strategies: 'injectManifest',
      srcDir: 'src',
      filename: 'sw.ts',
      injectRegister: false,
      includeAssets: ['icon.svg', 'icon-192.png', 'icon-512.png', 'icon-maskable-512.png', 'apple-touch-icon.png'],
      manifest: {
        name: 'WorkIVE HCM',
        short_name: 'WorkIVE',
        description: 'Human capital management: self-service, leave, attendance, payroll and assets.',
        theme_color: '#4f46e5',
        background_color: '#f8fafc',
        display: 'standalone',
        start_url: '/',
        scope: '/',
        icons: [
          { src: '/icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: '/icon-512.png', sizes: '512x512', type: 'image/png' },
          { src: '/icon-maskable-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
          { src: '/icon.svg', sizes: 'any', type: 'image/svg+xml' }
        ],
        shortcuts: [
          { name: 'Punch in/out', url: '/me/attendance', icons: [{ src: '/icon-192.png', sizes: '192x192' }] },
          { name: 'Apply leave', url: '/me/leave', icons: [{ src: '/icon-192.png', sizes: '192x192' }] },
          { name: 'Approvals', url: '/approvals', icons: [{ src: '/icon-192.png', sizes: '192x192' }] }
        ]
      },
      injectManifest: { globPatterns: ['**/*.{js,css,html,svg,png,woff2}'], maximumFileSizeToCacheInBytes: 4 * 1024 * 1024 },
      devOptions: { enabled: false }
    })
  ],
  resolve: { alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) } },
  server: {
    port: 5173,
    proxy: {
      '/api': { target: api, changeOrigin: false },
      '/hubs': { target: api, ws: true },
      '/health': api,
      '/openapi': api,
      '/scalar': api
    }
  },
  build: { outDir: 'dist', sourcemap: false, chunkSizeWarningLimit: 1500 },
  test: { environment: 'jsdom', globals: true, include: ['src/**/*.spec.ts'] }
})
