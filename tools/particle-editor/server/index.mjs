#!/usr/bin/env node
// Standalone editor server: serves the built front end (dist/) and the file API.
//
//   node server/index.mjs [--data <Data/Particles folder>] [--port 5178] [--open]
//
// The data folder defaults to RIXUO_PARTICLES_DIR, then to the client's source folder
// (src/ClassicUO.Client/Data/Particles), which is what scripts/run-dev.ps1 points the
// game at, so saved files reload in the running client.

import { spawn } from 'node:child_process';
import { existsSync, promises as fs } from 'node:fs';
import { createServer } from 'node:http';
import { dirname, extname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createApi } from './api.mjs';
import { inside } from './files.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const distDir = resolve(here, '..', 'dist');

export function defaultDataDir() {
  return process.env.RIXUO_PARTICLES_DIR || resolve(here, '..', '..', '..', 'src', 'ClassicUO.Client', 'Data', 'Particles');
}

function parseArgs(argv) {
  const args = { data: defaultDataDir(), port: 5178, open: false };

  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];

    if (a === '--data') {
      args.data = resolve(argv[++i]);
    } else if (a === '--port') {
      args.port = Number(argv[++i]);
    } else if (a === '--open') {
      args.open = true;
    } else if (a === '--help' || a === '-h') {
      console.log('usage: node server/index.mjs [--data <dir>] [--port 5178] [--open]');
      process.exit(0);
    } else {
      console.error(`unknown argument ${a}`);
      process.exit(2);
    }
  }

  return args;
}

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.ico': 'image/x-icon',
  '.json': 'application/json; charset=utf-8',
  '.woff2': 'font/woff2'
};

async function serveStatic(req, res) {
  if (req.method !== 'GET' && req.method !== 'HEAD') {
    res.writeHead(405).end();

    return;
  }

  let path = decodeURIComponent(new URL(req.url, 'http://localhost').pathname);

  if (path === '/' || !extname(path)) {
    path = '/index.html';
  }

  let file;

  try {
    file = inside(distDir, '.' + path);
  } catch {
    res.writeHead(400).end();

    return;
  }

  try {
    const bytes = await fs.readFile(file);
    res.writeHead(200, {
      'Content-Type': MIME[extname(file).toLowerCase()] || 'application/octet-stream',
      'Cache-Control': path.startsWith('/assets/') ? 'public, max-age=31536000, immutable' : 'no-cache',
      'X-Content-Type-Options': 'nosniff'
    });
    res.end(req.method === 'HEAD' ? undefined : bytes);
  } catch {
    res.writeHead(404, { 'Content-Type': 'text/plain' }).end('not found');
  }
}

function openBrowser(url) {
  const [cmd, args] =
    process.platform === 'win32'
      ? ['cmd', ['/c', 'start', '""', url]]
      : process.platform === 'darwin'
        ? ['open', [url]]
        : ['xdg-open', [url]];

  spawn(cmd, args, { stdio: 'ignore', detached: true }).unref();
}

const args = parseArgs(process.argv.slice(2));

if (!existsSync(resolve(distDir, 'index.html'))) {
  console.error('dist/ is missing: run "npm run build" first (or "npm run dev" for the dev server).');
  process.exit(1);
}

if (!existsSync(args.data)) {
  console.error(`data folder not found: ${args.data}`);
  process.exit(1);
}

const api = createApi({ dataDir: args.data, log: (m) => console.log(`[editor] ${m}`) });
const server = createServer(async (req, res) => {
  if (!(await api.handle(req, res))) {
    await serveStatic(req, res);
  }
});

server.on('error', (err) => {
  console.error(err.code === 'EADDRINUSE' ? `port ${args.port} is in use (is the editor already running?)` : err.message);
  process.exit(1);
});

server.listen(args.port, '127.0.0.1', () => {
  const url = `http://127.0.0.1:${args.port}/`;
  console.log(`Particle editor: ${url}`);
  console.log(`Data folder:     ${api.root}`);

  if (args.open) {
    openBrowser(url);
  }
});

for (const signal of ['SIGINT', 'SIGTERM']) {
  process.on(signal, () => {
    api.close();
    server.close();
    process.exit(0);
  });
}
