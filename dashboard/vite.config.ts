import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import tailwindcss from '@tailwindcss/vite';
import { VitePWA } from 'vite-plugin-pwa';

// During development the dashboard runs on Vite's dev server and proxies /api and /ws to a
// running agent, so the browser still sees a single origin (exactly like production, where the
// agent serves the built files itself).
//
//   DEXPANEL_AGENT=http://192.168.1.50:8420 npm run dev
const agent = process.env.DEXPANEL_AGENT ?? 'http://127.0.0.1:8420';

export default defineConfig({
  plugins: [
    react(),
    tailwindcss(),
    // Installable home-screen app. The service worker only caches the app shell (it needs HTTPS);
    // live data (/api, /ws) and the setup pages always go to the agent.
    VitePWA({
      registerType: 'autoUpdate',
      injectRegister: 'auto',
      includeAssets: ['favicon.svg', 'icons/apple-touch-icon.png'],
      manifest: {
        name: 'DexPanel',
        short_name: 'DexPanel',
        description: 'PC hardware monitor',
        start_url: '/',
        scope: '/',
        display: 'standalone',
        orientation: 'landscape',
        background_color: '#000000',
        theme_color: '#000000',
        icons: [
          { src: '/icons/icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: '/icons/icon-512.png', sizes: '512x512', type: 'image/png' },
          { src: '/icons/icon-maskable-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
        ],
      },
      workbox: {
        globPatterns: ['**/*.{js,css,html,svg,png,webmanifest}'],
        navigateFallback: 'index.html',
        navigateFallbackDenylist: [/^\/api/, /^\/ws/, /^\/setup/, /^\/ca\.cer/],
        cleanupOutdatedCaches: true,
        clientsClaim: true,
        skipWaiting: true,
        runtimeCaching: [],
      },
    }),
  ],
  server: {
    host: true, // reachable from the iPhone on the LAN during development
    port: 5173,
    proxy: {
      '/api': { target: agent, changeOrigin: true },
      '/ws': {
        target: agent,
        ws: true,
        changeOrigin: true,
        // The agent only accepts same-origin WebSockets; present the agent's own origin.
        configure: (proxy) => {
          proxy.on('proxyReqWs', (proxyReq) => proxyReq.setHeader('origin', agent));
        },
      },
    },
  },
  build: {
    outDir: 'dist',
    target: 'safari16',
    sourcemap: false,
  },
  test: {
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
});
