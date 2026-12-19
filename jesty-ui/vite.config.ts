import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv } from 'vite'

export default defineConfig(({ mode }) => {
  const serverUrl = loadEnv(mode, process.cwd(), '').JESTY_SERVER_URL || 'http://127.0.0.1:5080'
  const proxy = {
    '/api': { target: serverUrl, changeOrigin: true },
    '/health': { target: serverUrl, changeOrigin: true },
  }

  return {
    plugins: [react()],
    define: {
      __APP_VERSION__: JSON.stringify(process.env.JESTY_VERSION_NAME || '0.0.0'),
    },
    server: {
      // Reachable from phones and tablets on the same network (the proxy keeps
      // /api same-origin, so no CORS is needed there).
      host: true,
      proxy,
    },
    preview: {
      host: true,
      proxy,
    },
  }
})
