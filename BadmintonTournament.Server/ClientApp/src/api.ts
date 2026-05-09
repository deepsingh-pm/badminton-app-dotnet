// Typed fetch wrappers for every endpoint in BadmintonTournament.Server's
// StateApiEndpoints. All paths are relative — Vite's dev proxy and the
// production same-origin SPA hosting both route them to the .NET server.

import type {
  AppConfig,
  LiveResponse,
  MasterState,
  Match,
  PutPlayerBody,
  PutTournamentBody,
  Rules,
  WaspBracket,
  WaspCurrentMatch,
  WaspPlayer,
  WaspStandings,
  WaspUpcoming,
} from './types';

export class ApiError extends Error {
  readonly status: number;
  readonly body: string;
  constructor(status: number, body: string, message?: string) {
    super(message ?? `HTTP ${status}: ${body || '(empty body)'}`);
    this.name = 'ApiError';
    this.status = status;
    this.body = body;
  }
}

interface OkResponse {
  ok: true;
}

interface OkDefaultsResponse extends OkResponse {
  defaults: Rules;
}

async function request<T>(input: string, init?: RequestInit): Promise<T> {
  let res: Response;
  try {
    res = await fetch(input, {
      ...init,
      headers: {
        ...(init?.body ? { 'Content-Type': 'application/json' } : {}),
        ...init?.headers,
      },
    });
  } catch (err) {
    // Surface network failures as ApiError(0, ...) so callers can branch
    // on a single error type instead of distinguishing fetch's TypeError.
    throw new ApiError(0, err instanceof Error ? err.message : String(err), `Network error: ${input}`);
  }
  if (!res.ok) {
    const body = await res.text().catch(() => '');
    throw new ApiError(res.status, body);
  }
  if (res.status === 204) return undefined as T;
  return (await res.json()) as T;
}

function jsonBody(body: unknown): RequestInit {
  return { method: 'PUT', body: JSON.stringify(body) };
}

// ---------- core CRUD ----------

export const getState = (): Promise<MasterState> => request<MasterState>('/api/state');

export const getConfig = (): Promise<AppConfig> => request<AppConfig>('/api/config');

export async function getMatch(id: string): Promise<Match | null> {
  try {
    return await request<Match>(`/api/match/${encodeURIComponent(id)}`);
  } catch (err) {
    if (err instanceof ApiError && err.status === 404) return null;
    throw err;
  }
}

export const getLive = (idsOnly = false): Promise<LiveResponse> =>
  request<LiveResponse>(`/api/live${idsOnly ? '?ids=1' : ''}`);

export const putTournament = (id: string, body: PutTournamentBody): Promise<OkResponse> =>
  request<OkResponse>(`/api/tournament/${encodeURIComponent(id)}`, jsonBody(body));

export const deleteTournament = (id: string): Promise<OkResponse> =>
  request<OkResponse>(`/api/tournament/${encodeURIComponent(id)}`, { method: 'DELETE' });

export const putPlayer = (id: string, body: PutPlayerBody): Promise<OkResponse> =>
  request<OkResponse>(`/api/player/${encodeURIComponent(id)}`, jsonBody(body));

export const deletePlayer = (id: string): Promise<OkResponse> =>
  request<OkResponse>(`/api/player/${encodeURIComponent(id)}`, { method: 'DELETE' });

export const putMetaDefaults = (rules: Rules): Promise<OkDefaultsResponse> =>
  request<OkDefaultsResponse>('/api/meta/defaults', jsonBody(rules));

// ---------- Wasp3D views ----------

export const getWaspCurrentMatch = (): Promise<WaspCurrentMatch> =>
  request<WaspCurrentMatch>('/api/wasp/current-match');

export const getWaspUpcoming = (limit = 5): Promise<WaspUpcoming> =>
  request<WaspUpcoming>(`/api/wasp/upcoming?limit=${limit}`);

export async function getWaspBracket(tournamentId: string): Promise<WaspBracket | null> {
  try {
    return await request<WaspBracket>(`/api/wasp/bracket/${encodeURIComponent(tournamentId)}`);
  } catch (err) {
    if (err instanceof ApiError && err.status === 404) return null;
    throw err;
  }
}

export async function getWaspStandings(groupId: string): Promise<WaspStandings | null> {
  try {
    return await request<WaspStandings>(`/api/wasp/standings/${encodeURIComponent(groupId)}`);
  } catch (err) {
    if (err instanceof ApiError && err.status === 404) return null;
    throw err;
  }
}

export async function getWaspPlayer(playerId: string): Promise<WaspPlayer | null> {
  try {
    return await request<WaspPlayer>(`/api/wasp/players/${encodeURIComponent(playerId)}`);
  } catch (err) {
    if (err instanceof ApiError && err.status === 404) return null;
    throw err;
  }
}

// ---------- assets ----------

// Stable URL for a player's photo on the shared drive. The server proxy
// resolves this against <Persistence.Assets.Photos.Wasp3dPath> with a
// fallback to the local cache directory; 404 means "no file uploaded
// yet" — Avatar's onError swaps in an initials placeholder.
export const photoAssetUrl = (playerId: string): string =>
  `/api/asset/photo/${encodeURIComponent(playerId)}.jpg`;

// Upload raw image bytes to /api/asset/photo/{playerId}. Use during
// player setup form submission to migrate a freshly-picked data: URL
// into a shared-drive file. Returns true on success; the caller then
// clears the player's inline photo field.
export async function uploadPhotoDataUrl(playerId: string, dataUrl: string): Promise<boolean> {
  if (!playerId || !dataUrl.startsWith('data:image/')) return false;
  const commaIdx = dataUrl.indexOf(',');
  if (commaIdx < 0) return false;
  const meta = dataUrl.substring(0, commaIdx);
  if (!meta.includes(';base64')) return false;
  // Decode the base64 chunk into a Blob so fetch can ship it as raw
  // bytes — same path the upload endpoint expects.
  const b64 = dataUrl.substring(commaIdx + 1);
  const binary = atob(b64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  const mimeMatch = meta.match(/^data:([^;]+)/);
  const mime = mimeMatch ? mimeMatch[1] : 'image/jpeg';
  try {
    const res = await fetch(`/api/asset/photo/${encodeURIComponent(playerId)}`, {
      method: 'POST',
      headers: { 'Content-Type': mime },
      body: bytes,
    });
    return res.ok;
  } catch {
    return false;
  }
}
