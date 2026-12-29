import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv } from 'vite'

export default defineConfig(({ mode }) => {
  const serverUrl = loadEnv(mode, process.cwd(), '').JESTY_SERVER_URL || 'http://127.0.0.1:5080'
  // The desktop shell binds its local bridge on this port (even in dev), and
  // these routes carry the per-launch token in a header. Proxy them so the
  // taskbar/media, offline and mini-player calls work under `tauri dev` too.
  const desktopBridge = 'http://127.0.0.1:43117'
  const proxy = {
    '/api': { target: serverUrl, changeOrigin: true },
    '/health': { target: serverUrl, changeOrigin: true },
    '/__media': { target: desktopBridge, changeOrigin: true },
    '/__audio': { target: desktopBridge, changeOrigin: true },
    '/__mini': { target: desktopBridge, changeOrigin: true },
    '/__overlay': { target: desktopBridge, changeOrigin: true },
    '/__offline': { target: desktopBridge, changeOrigin: true },
    '/__update': { target: desktopBridge, changeOrigin: true },
    '/__keybinds': { target: desktopBridge, changeOrigin: true },
  }

  return {
    plugins: [react()],
    define: {
      __APP_VERSION__: JSON.stringify(process.env.JESTY_VERSION_NAME || '0.0.0'),
    },
    build: {
      rolldownOptions: {
        output: {
          // Keep React in its own cacheable chunk instead of one oversized app
          // bundle; the desktop shell serves local files, so extra chunks are
          // free and the browser can reuse the framework between builds.
          codeSplitting: {
            groups: [
              {
                name: 'react',
                test: /node_modules[\\/](react|react-dom|scheduler)[\\/]/,
                priority: 20,
              },
              {
                name: 'vendor',
                test: /node_modules[\\/]/,
                priority: 10,
                maxSize: 350_000,
              },
            ],
          },
        },
      },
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
