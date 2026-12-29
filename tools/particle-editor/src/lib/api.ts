import type { DocKind, TextureInfo } from '../types';

export interface DiskDoc {
  path: string;
  kind: DocKind;
  id: string;
  text: string;
  hash: string;
}

export interface DiskState {
  dir: string;
  docs: DiskDoc[];
  textures: TextureInfo[];
}

/** The running client, as reported through Data/Particles/.editor/client.json. */
export interface GameStatus {
  connected: boolean;
  pid?: number | null;
  inGame?: boolean;
  player?: string | null;
  version?: number;
  effects?: number;
  warnings?: number;
  particles?: number;
  /** Your character's buffs right now, as the server sent them (buff icon names). */
  buffs?: string[];
  /** Buffs worked out from your stat changes (Bless, Curse) on servers that send no buffs. */
  detectedBuffs?: string[];
  ack?: { seq: number; ok: boolean; message: string } | null;
}

export type GameCommand = (
  | { action: 'play'; effect: string; height?: number }
  | { action: 'stop' }
  | { action: 'fire'; binding: string; tiles?: number }
  | { action: 'hide' }
) & {
  /** Emitters hidden in the game, as "effect/emitter". Sent with every command. */
  hidden?: string[];
  /** Effect ids whose light is hidden. */
  hiddenLights?: string[];
};

export class ApiError extends Error {
  constructor(
    public status: number,
    message: string,
    public body: any
  ) {
    super(message);
  }
}

async function call<T>(method: string, url: string, body?: unknown, type = 'application/json'): Promise<T> {
  const init: RequestInit = { method, headers: {} };

  if (body !== undefined) {
    (init.headers as Record<string, string>)['Content-Type'] = type;
    init.body = type === 'application/json' ? JSON.stringify(body) : (body as BodyInit);
  }

  const res = await fetch(url, init);
  let data: any = null;

  try {
    data = await res.json();
  } catch {
    // non-JSON error page
  }

  if (!res.ok) {
    throw new ApiError(res.status, data?.error ?? `${res.status} ${res.statusText}`, data);
  }

  return data as T;
}

export const api = {
  state: () => call<DiskState>('GET', '/api/state'),
  putDoc: (path: string, text: string, baseHash: string | null) =>
    call<{ path: string; hash: string }>('PUT', '/api/doc', { path, text, baseHash }),
  deleteDoc: (path: string, baseHash: string | null) => call<{ deleted: boolean }>('DELETE', '/api/doc', { path, baseHash }),
  putTexture: (name: string, png: Blob, overwrite: boolean) =>
    call<{ path: string; width: number; height: number }>(
      'PUT',
      `/api/texture/${encodeURIComponent(name)}.png${overwrite ? '?overwrite=1' : ''}`,
      png,
      'image/png'
    ),
  deleteTexture: (path: string) =>
    call<{ deleted: boolean }>('DELETE', `/api/texture/${path.replace(/^textures\//, '').split('/').map(encodeURIComponent).join('/')}`, {}),
  game: () => call<GameStatus>('GET', '/api/game'),
  command: (cmd: GameCommand) => call<{ seq: number; game: GameStatus }>('POST', '/api/game/command', cmd),
  textureUrl: (t: TextureInfo) =>
    `/api/texture/${t.path.replace(/^textures\//, '').split('/').map(encodeURIComponent).join('/')}?h=${t.hash}`
};
