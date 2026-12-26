import react from '@vitejs/plugin-react'
import { defineConfig, type ProxyOptions } from 'vite'

// For `just dev`: this server has the page, the panel has the rest.
const backend = process.env.PEEKLAB_BACKEND ?? 'http://127.0.0.1:27420'
const port = 27430
const toPanel: ProxyOptions = {
  target: backend,
  changeOrigin: true,
  configure: proxy => proxy.on('proxyReq', (request, { headers }) => {
    // Only our own page counts as the panel's page. Any other origin stays as it is, so that the panel refuses it.
    if (headers.origin === `http://127.0.0.1:${port}`) request.setHeader('origin', backend)
  }),
}

export default defineConfig({
  plugins: [react()],
  // The security rules of the backend do not allow files from data: addresses, except images.
  build: { assetsInlineLimit: 0 },
  // The cookie of the panel belongs to 127.0.0.1, so the page must not open as localhost.
  server: { host: '127.0.0.1', port, strictPort: true, cors: false, proxy: { '/api': toPanel, '/open': toPanel } },
})
