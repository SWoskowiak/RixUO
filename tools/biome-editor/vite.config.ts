/// <reference types="vitest/config" />
import vue from '@vitejs/plugin-vue';
import { defineConfig, type Plugin } from 'vite';
import { createApi, defaultDataDir } from './server/api.mjs';

/** Mounts the same file API the standalone server uses, so "npm run dev" works end to end. */
function weatherApi(): Plugin {
  return {
    name: 'weather-api',
    configureServer(server) {
      const api = createApi({ dataDir: defaultDataDir(), log: (m: string) => server.config.logger.info(`[editor] ${m}`) });

      server.middlewares.use(async (req, res, next) => {
        if (!(await api.handle(req, res))) {
          next();
        }
      });
      server.httpServer?.on('close', () => api.close());
    }
  };
}

export default defineConfig({
  plugins: [vue(), weatherApi()],
  server: { host: '127.0.0.1', port: 5181, strictPort: false },
  test: { environment: 'node', include: ['tests/**/*.test.ts'] }
});
