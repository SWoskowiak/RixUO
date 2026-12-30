import type { IncomingMessage, ServerResponse } from 'node:http';

export interface WeatherApi {
  handle(req: IncomingMessage, res: ServerResponse): Promise<boolean>;
  close(): void;
  readonly file: string;
}

export function defaultDataDir(): string;
export function createApi(options: { dataDir: string; log?: (message: string) => void }): WeatherApi;
