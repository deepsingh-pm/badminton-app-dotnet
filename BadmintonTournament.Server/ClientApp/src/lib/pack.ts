// In-memory tournament shape used by the screens. Distinct from the on-the-
// wire MasterState shape — the screens want flat per-tournament dicts of
// matches/groups + a thin match shape (teamA/teamB are id strings here, not
// expanded snapshots). pack/unpack translate between the two so the screens
// don't have to think about the master-file model.
//
// Direct port of the unpackTournament/packTournament pair from Node app.jsx.

import type {
  Group as WireGroup,
  Match as WireMatch,
  Player,
  PutTournamentBody,
  Rules,
  Tournament as WireTournament,
} from '../types';
import { DEFAULT_RULES, FORMATS } from './scoring';

export type MatchStage = 'group' | 'knockout' | 'dayMatch';
export type RoundCode = 'QF' | 'SF' | 'F';

export interface FormatConfig {
  groups: number;
  perGroup: number;
  advance: number;
  bracket: RoundCode[];
}

export interface WorkingTeam {
  id: string;
  seed: number | null;
  label: string;
  playerIds: string[];
  players: string[]; // player names (parallel to playerIds)
}

export interface WorkingMatch {
  id: string;
  teamA: string;
  teamB: string;
  games: { scoreA: number; scoreB: number; servers: string[]; scorers: ('A' | 'B')[] }[];
  stage: MatchStage;
  groupId?: string;
  round?: RoundCode;
  slot?: number;
  // Service tracking — playerId of the next rally's server, or null until
  // the operator picks a starting server for the current game.
  servingPlayerId: string | null;
}

export interface WorkingGroup {
  id: string;
  name: string;
  teamIds: string[];
  matchIds: string[];
}

export interface WorkingBracket {
  rounds: RoundCode[];
  matchesByRound: Record<string, string[]>;
}

export interface WorkingTournament {
  id: string;
  name: string;
  type: 'tournament' | 'dayMatch';
  format: 'singles' | 'doubles' | string;
  teamCount: number;
  status: string;
  rules: Rules;
  championId: string | null;
  createdAt: number;
  updatedAt: number;
  teams: WorkingTeam[];
  groups: WorkingGroup[];
  matches: Record<string, WorkingMatch>;
  bracket: WorkingBracket;
  formatConfig: FormatConfig | null;
  /** Roster from the master state, for resolving expanded player records. */
  roster?: Record<string, Player>;
}

export function unpackTournament(
  td: WireTournament,
  allMatches: Record<string, WireMatch>,
  allGroups: Record<string, WireGroup>,
): WorkingTournament {
  const isDayMatch = td.type === 'dayMatch';

  const matches: Record<string, WorkingMatch> = {};
  for (const mid of Object.keys(allMatches)) {
    const m = allMatches[mid];
    if (!m || m.tournamentId !== td.id) continue;
    matches[mid] = {
      id: mid,
      teamA: m.teamA?.id ?? '',
      teamB: m.teamB?.id ?? '',
      games: Array.isArray(m.games) && m.games.length
        ? m.games.map((g) => ({
            scoreA: g.scoreA || 0,
            scoreB: g.scoreB || 0,
            // Pre-rally service log + per-rally scoring side. Older
            // matches without these on disk get empty arrays — undo
            // falls back to deriveScorersFromServers for the legacy
            // shape.
            servers: Array.isArray(g.servers) ? g.servers.slice() : [],
            scorers: Array.isArray(g.scorers) ? g.scorers.slice() : [],
          }))
        : [{ scoreA: 0, scoreB: 0, servers: [], scorers: [] }],
      stage: (m.stage || (isDayMatch ? 'dayMatch' : 'group')) as MatchStage,
      groupId: m.groupId,
      round: m.round,
      slot: m.slot,
      servingPlayerId: m.servingPlayerId ?? null,
    };
  }

  const teams: WorkingTeam[] = (td.teams || []).map((team) => ({
    id: team.id,
    seed: team.seed ?? null,
    label: team.label,
    playerIds: team.playerIds || [],
    players: team.playerNames || [],
  }));

  const groupIds = td.groupIds || [];
  const groups: WorkingGroup[] = groupIds
    .map((gid) => allGroups[gid])
    .filter((g): g is WireGroup => !!g)
    .map((g) => ({ id: g.id, name: g.name, teamIds: g.teamIds || [], matchIds: g.matchIds || [] }));

  const formatConfig = (td.teamCount && FORMATS[td.teamCount]) || null;
  const bracketRounds: RoundCode[] = td.bracket?.rounds || (formatConfig ? formatConfig.bracket : []);
  const matchesByRound: Record<string, string[]> = {};
  for (const round of bracketRounds) {
    matchesByRound[round] = td.bracket?.matchIdsByRound?.[round] || [];
  }

  return {
    id: td.id,
    name: td.name,
    type: td.type || 'tournament',
    format: td.format ?? 'singles',
    teamCount: td.teamCount ?? teams.length,
    status: td.status ?? '',
    rules: td.rules || DEFAULT_RULES,
    championId: td.champion?.teamId || null,
    createdAt: td.createdAt ?? Date.now(),
    updatedAt: td.updatedAt ?? Date.now(),
    teams,
    groups,
    matches,
    bracket: { rounds: bracketRounds, matchesByRound },
    formatConfig,
  };
}

// Translate the in-memory working shape back into the PUT /api/tournament
// body: thin matches keyed by id, groups dict, and the stripped tournament
// skeleton. Server expands and recomputes derived fields.
export function packTournament(t: WorkingTournament): PutTournamentBody {
  const teams = t.teams.map((team) => ({
    id: team.id,
    seed: team.seed,
    label: team.label,
    playerIds: team.playerIds || [],
    playerNames: team.players || [],
  }));

  const matches: PutTournamentBody['matches'] = {};
  const groups: PutTournamentBody['groups'] = {};
  const matchIds: string[] = [];

  const addThin = (m: WorkingMatch, stage: MatchStage, extra?: { groupId?: string; round?: RoundCode; slot?: number }) => {
    matches![m.id] = {
      id: m.id,
      teamAId: m.teamA,
      teamBId: m.teamB,
      games: (m.games || []).map((g) => ({
        scoreA: g.scoreA || 0,
        scoreB: g.scoreB || 0,
        servers: Array.isArray(g.servers) ? g.servers.slice() : [],
        scorers: Array.isArray(g.scorers) ? g.scorers.slice() : [],
      })),
      stage,
      servingPlayerId: m.servingPlayerId ?? null,
      ...(extra || {}),
    };
    matchIds.push(m.id);
  };

  if (t.type === 'dayMatch') {
    for (const mid of Object.keys(t.matches || {})) {
      addThin(t.matches[mid], 'dayMatch');
    }
    const tournament: PutTournamentBody['tournament'] = {
      id: t.id,
      name: t.name,
      type: 'dayMatch',
      format: t.format,
      status: t.status,
      rules: t.rules || DEFAULT_RULES,
      teams,
      matchIds,
      createdAt: t.createdAt,
      updatedAt: t.updatedAt,
    };
    if (t.championId) {
      const champ = teams.find((x) => x.id === t.championId);
      if (champ) tournament.champion = { teamId: champ.id, label: champ.label };
    }
    return { tournament, groups, matches };
  }

  const groupIds: string[] = [];
  (t.groups || []).forEach((g, i) => {
    groups![g.id] = {
      id: g.id,
      tournamentId: t.id,
      name: g.name,
      index: i,
      teamIds: g.teamIds || [],
      matchIds: g.matchIds || [],
    };
    groupIds.push(g.id);
    for (const mid of g.matchIds || []) {
      const m = t.matches[mid];
      if (!m) continue;
      addThin(m, 'group', { groupId: g.id });
    }
  });

  const rounds = (t.bracket && Array.isArray(t.bracket.rounds)) ? t.bracket.rounds : [];
  const matchIdsByRound: Record<string, string[]> = {};
  let knockoutStarted = false;
  for (const round of rounds) {
    const ids = (t.bracket.matchesByRound && t.bracket.matchesByRound[round]) || [];
    if (ids.length) knockoutStarted = true;
    matchIdsByRound[round] = ids;
    for (const mid of ids) {
      const m = t.matches[mid];
      if (!m) continue;
      addThin(m, 'knockout', { round, slot: m.slot });
    }
  }

  const tournament: PutTournamentBody['tournament'] = {
    id: t.id,
    name: t.name,
    type: 'tournament',
    format: t.format,
    teamCount: t.teamCount,
    status: t.status,
    rules: t.rules || DEFAULT_RULES,
    teams,
    groupIds,
    matchIds,
    createdAt: t.createdAt,
    updatedAt: t.updatedAt,
  };
  if (knockoutStarted) {
    tournament.bracket = { rounds, matchIdsByRound };
  }
  if (t.championId) {
    const champ = teams.find((x) => x.id === t.championId);
    if (champ) tournament.champion = { teamId: champ.id, label: champ.label };
  }
  return { tournament, groups, matches };
}
