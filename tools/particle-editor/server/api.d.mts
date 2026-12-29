import type { IncomingMessage, ServerResponse } from 'node:http';

export interface ParticleApi {
  handle(req: IncomingMessage, res: ServerResponse): Promise<boolean>;
  close(): void;
  readonly root: string;
}

export const LINK_FOLDER: string;
export function createApi(options: { dataDir: string; log?: (message: string) => void }): ParticleApi;
export function isLocalHost(host: string | undefined | null): boolean;
export function classifyDocPath(path: unknown): { kind: 'config' | 'bindings' | 'effect'; id: string } | null;
