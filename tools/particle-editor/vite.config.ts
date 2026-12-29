/// <reference types="vitest/config" />
import vue from '@vitejs/plugin-vue';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { defineConfig, type Plugin } from 'vite';
import { createApi } from './server/api.mjs';

const defaultData = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', 'src', 'ClassicUO.Client', 'Data', 'Particles');

/** Mounts the same file API the standalone server uses, so "npm run dev" works end to end. */
function particleApi(): Plugin {
  return {
    name: 'particle-api',
    configureServer(server) {
      const api = createApi({
        dataDir: process.env.RIXUO_PARTICLES_DIR || defaultData,
        log: (m: string) => server.config.logger.info(`[editor] ${m}`)
      });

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
  plugins: [vue(), particleApi()],
  server: { host: '127.0.0.1', port: 5179, strictPort: false },
  test: { environment: 'node', include: ['tests/**/*.test.ts'] }
});
