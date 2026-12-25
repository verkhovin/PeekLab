import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [react()],
  // The security rules of the backend do not allow files from data: addresses, except images.
  build: { assetsInlineLimit: 0 },
})
