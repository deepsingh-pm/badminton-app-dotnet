// Thin storage helpers used by the screens. They sit on top of api.ts so the
// existing screens (which were written against the master-file API) can use
// the same call shapes as the Node version. Translation between the working
// in-memory tournament and the wire format happens in pack.ts.

import { deleteTournament as apiDeleteTournament, getState, putMetaDefaults, putPlayer, putTournament } from '../api';
import type { MasterState, Player, Rules } from '../types';
import { packTournament, unpackTournament, type WorkingTournament } from './pack';
import { DEFAULT_RULES } from './scoring';

const EMPTY_REMOTE_STATE = (): MasterState => ({
  meta: { version: 3, updatedAt: null, defaults: { ...DEFAULT_RULES } },
  live: { currentMatchId: null, nextMatchId: null },
  players: {},
  tournaments: {},
  groups: {},
  matches: {},
});

export async function loadState(): Promise<MasterState> {
  try {
    return await getState();
  } catch (e) {
    console.error('loadState', e);
    return EMPTY_REMOTE_STATE();
  }
}

export interface IndexEntry {
  id: string;
  name: string;
  type: 'tournament' | 'dayMatch';
  format: string | null;
  teamCount: number | null;
  status: string | null;
  matchId: string | undefined;
  createdAt: number | null;
  updatedAt: number | null;
}

export function indexFromState(state: MasterState): IndexEntry[] {
  return Object.values(state.tournaments || {}).map((t) => ({
    id: t.id,
    name: t.name,
    type: t.type || 'tournament',
    format: t.format ?? null,
    teamCount: t.teamCount ?? null,
    status: t.status,
    matchId: t.type === 'dayMatch' ? (t.matchIds?.[0]) : undefined,
    createdAt: t.createdAt,
    updatedAt: t.updatedAt,
  }));
}

export async function loadIndex(): Promise<IndexEntry[]> {
  return indexFromState(await loadState());
}

export function tournamentFromState(state: MasterState, id: string): WorkingTournament | null {
  const t = state.tournaments?.[id];
  if (!t) return null;
  const unpacked = unpackTournament(t, state.matches || {}, state.groups || {});
  unpacked.roster = state.players || {};
  return unpacked;
}

export async function loadTournament(id: string): Promise<WorkingTournament | null> {
  const state = await loadState();
  return tournamentFromState(state, id);
}

export async function loadPlayers(): Promise<Record<string, Player>> {
  return (await loadState()).players || {};
}

export async function saveTournament(t: WorkingTournament, newPlayers: Player[] = []): Promise<void> {
  try {
    const body = packTournament(t);
    if (newPlayers.length > 0) body.newPlayers = newPlayers;
    await putTournament(t.id, body);
  } catch (e) {
    console.error('saveTournament', e);
  }
}

export async function savePlayer(player: Player): Promise<void> {
  if (!player || !player.id) return;
  try {
    await putPlayer(player.id, {
      name: player.name,
      country: player.country,
      photo: player.photo,
      createdAt: player.createdAt ?? undefined,
    });
  } catch (e) {
    console.error('savePlayer', e);
  }
}

export async function deleteTournament(id: string): Promise<void> {
  try {
    await apiDeleteTournament(id);
  } catch (e) {
    console.error('deleteTournament', e);
  }
}

export async function loadDefaults(): Promise<Rules> {
  const state = await loadState();
  const d = state.meta?.defaults;
  if (
    d &&
    Number.isInteger(d.pointsToWin) &&
    Number.isInteger(d.pointsCap) &&
    Number.isInteger(d.gamesToWin)
  ) {
    return d;
  }
  return { ...DEFAULT_RULES };
}

export async function saveDefaults(rules: Rules): Promise<{ defaults: Rules } | null> {
  try {
    const r = await putMetaDefaults(rules);
    return { defaults: r.defaults };
  } catch (e) {
    console.error('saveDefaults', e);
    return null;
  }
}
