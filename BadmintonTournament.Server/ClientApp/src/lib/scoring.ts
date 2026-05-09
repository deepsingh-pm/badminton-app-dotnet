// Pure scoring + standings logic. Direct port of the equivalents in
// Node app.jsx — every function takes the active tournament's `rules`
// object so per-tournament rules (e.g. an 11-point format, best of 5)
// compute correctly. A missing rules arg or missing field falls back
// to BWF defaults.

import type { Rules } from '../types';
import type { FormatConfig, WorkingGroup, WorkingMatch, WorkingTeam } from './pack';

export const DEFAULT_RULES: Rules = { pointsToWin: 21, pointsCap: 30, gamesToWin: 2 };

export const FORMATS: Record<number, FormatConfig> = {
  4: { groups: 1, perGroup: 4, advance: 4, bracket: ['SF', 'F'] },
  6: { groups: 2, perGroup: 3, advance: 2, bracket: ['SF', 'F'] },
  8: { groups: 2, perGroup: 4, advance: 2, bracket: ['SF', 'F'] },
  12: { groups: 4, perGroup: 3, advance: 2, bracket: ['QF', 'SF', 'F'] },
  16: { groups: 4, perGroup: 4, advance: 2, bracket: ['QF', 'SF', 'F'] },
};

export const ROUND_LABELS: Record<string, string> = {
  QF: 'Quarter-finals',
  SF: 'Semi-finals',
  F: 'Final',
};

export function statusLabel(s: string | null | undefined): string {
  const map: Record<string, string> = {
    setup: 'Setting up',
    group: 'Group stage',
    knockout: 'Knockouts',
    complete: 'Complete',
    live: 'In progress',
  };
  return (s && map[s]) || s || '';
}

export function fmtDate(ts: number | string | Date): string {
  return new Date(ts).toLocaleDateString(undefined, { month: 'short', day: 'numeric', year: 'numeric' });
}

export function isGameWon(scoreA: number, scoreB: number, rules?: Rules): boolean {
  const r = rules || DEFAULT_RULES;
  const ptw = r.pointsToWin ?? DEFAULT_RULES.pointsToWin;
  const cap = r.pointsCap ?? DEFAULT_RULES.pointsCap;
  const max = Math.max(scoreA, scoreB);
  if (max >= cap) return true;
  return max >= ptw && Math.abs(scoreA - scoreB) >= 2;
}

export function gameWinner(scoreA: number, scoreB: number, rules?: Rules): 'A' | 'B' | null {
  return isGameWon(scoreA, scoreB, rules) ? (scoreA > scoreB ? 'A' : 'B') : null;
}

export interface MatchState {
  aWins: number;
  bWins: number;
  complete: boolean;
  winner: 'A' | 'B' | null;
  lastCompleteIdx: number;
}

export function computeMatchState(
  games: ReadonlyArray<{ scoreA: number; scoreB: number }>,
  rules?: Rules,
): MatchState {
  const r = rules || DEFAULT_RULES;
  const gtw = r.gamesToWin ?? DEFAULT_RULES.gamesToWin;
  let aWins = 0;
  let bWins = 0;
  let lastCompleteIdx = -1;
  games.forEach((g, idx) => {
    const w = gameWinner(g.scoreA, g.scoreB, r);
    if (w === 'A') aWins++;
    if (w === 'B') bWins++;
    if (w) lastCompleteIdx = idx;
  });
  const complete = aWins >= gtw || bWins >= gtw;
  const winner: 'A' | 'B' | null = aWins >= gtw ? 'A' : bWins >= gtw ? 'B' : null;
  return { aWins, bWins, complete, winner, lastCompleteIdx };
}

// ==================== SERVICE ROTATION ====================

// Which side ('A'/'B'/null) does this player belong to in the given match?
export function teamSideForPlayer(
  playerId: string | null | undefined,
  teamA: WorkingTeam | undefined,
  teamB: WorkingTeam | undefined,
): 'A' | 'B' | null {
  if (!playerId) return null;
  if ((teamA?.playerIds || []).includes(playerId)) return 'A';
  if ((teamB?.playerIds || []).includes(playerId)) return 'B';
  return null;
}

// Reconstruct the per-rally scoring side from a game's service log when
// the game has no recorded `scorers[]` (matches written before scorer
// tracking landed). The derivation rule is the inverse of nextServerFor:
//
//   * If service was retained for the next rally — i.e. the next server
//     is on the same team as the previous server — then the serving side
//     scored.
//   * If service flipped to the other team, the receiving side scored.
//
// `nextServerAfterLast` is the player who would serve the rally AFTER the
// last entry in servers[] — i.e. match.servingPlayerId at the moment the
// caller is reading. When unknown (game just won, server cleared), the
// last rally's scorer is treated as the same team as the last server (a
// best-effort default; undo across game boundaries is guarded against
// elsewhere). Earlier rallies are unaffected because each rally's "next
// server" is the next entry in servers[].
//
// Returns an array of length servers.length. Returns [] for empty input.
export function deriveScorersFromServers(
  servers: ReadonlyArray<string>,
  nextServerAfterLast: string | null | undefined,
  teamA: WorkingTeam | undefined,
  teamB: WorkingTeam | undefined,
): ('A' | 'B')[] {
  const out: ('A' | 'B')[] = [];
  for (let i = 0; i < servers.length; i++) {
    const here = teamSideForPlayer(servers[i], teamA, teamB);
    const next = i + 1 < servers.length
      ? teamSideForPlayer(servers[i + 1], teamA, teamB)
      : teamSideForPlayer(nextServerAfterLast, teamA, teamB);
    if (here === null) {
      // Server doesn't resolve to either team — defensive: skip rather
      // than guess. Caller should surface this as "scorers unknown".
      out.push('A');
      continue;
    }
    if (next === null) {
      // No post-rally next server known. Treat as service-retained.
      out.push(here);
      continue;
    }
    out.push(here === next ? here : (here === 'A' ? 'B' : 'A'));
  }
  return out;
}

export interface UndoResult {
  game: { scoreA: number; scoreB: number; servers: string[]; scorers: ('A' | 'B')[] };
  restoredServerId: string | null;
  scoredSide: 'A' | 'B' | null;
}

// Reverse the last scored rally in a game. The recorded scorers[] log is
// authoritative; for legacy games written before scorer tracking landed,
// we derive the popped rally's scorer from the service log (service-
// retained → server's team scored; service-flipped → receiver scored).
//
// Returns the post-undo game + the player who should now be serving (the
// pre-rally server we just popped) + which side's score was decremented
// (mostly for tests / telemetry — callers don't need it for state
// management).
//
// `currentServerId` is match.servingPlayerId at the moment undo is invoked
// — i.e. who would have served the NEXT rally. Used as the post-rally
// next server for the legacy fallback derivation.
//
// Returns null in all fields when the game has no rallies to undo.
export function undoLastRally(
  game: { scoreA: number; scoreB: number; servers?: string[]; scorers?: ('A' | 'B')[] },
  currentServerId: string | null | undefined,
  teamA: WorkingTeam | undefined,
  teamB: WorkingTeam | undefined,
): UndoResult | null {
  if (game.scoreA + game.scoreB === 0) return null;

  const servers = (game.servers || []).slice();
  const scorers = (game.scorers || []).slice();
  const poppedServer = servers.pop();
  let scoredSide: 'A' | 'B' | undefined = scorers.pop();

  if (scoredSide === undefined) {
    // Legacy game without recorded scorers — derive from the full service
    // log + the post-rally next server. Take the LAST entry of the
    // derivation (covers the rally we just popped).
    const fullServers = game.servers || [];
    const derived = deriveScorersFromServers(fullServers, currentServerId, teamA, teamB);
    scoredSide = derived[derived.length - 1];
  }

  let nextScoreA = game.scoreA;
  let nextScoreB = game.scoreB;
  if (scoredSide === 'A') {
    nextScoreA = Math.max(0, nextScoreA - 1);
  } else if (scoredSide === 'B') {
    nextScoreB = Math.max(0, nextScoreB - 1);
  } else {
    // Pre-service-tracking match (no servers, no scorers, no recorded
    // server id). Fall back to the legacy "decrement higher score"
    // heuristic so undo still does something for very old data.
    if (nextScoreA >= nextScoreB) {
      nextScoreA = Math.max(0, nextScoreA - 1);
    } else {
      nextScoreB = Math.max(0, nextScoreB - 1);
    }
  }

  return {
    game: { scoreA: nextScoreA, scoreB: nextScoreB, servers, scorers },
    restoredServerId: poppedServer ?? null,
    scoredSide: scoredSide ?? null,
  };
}

// Compute who serves the next rally given the previous server, who won
// the rally (winnerSide), and the post-rally scores. v1 ruleset:
//
//   Singles: winner of the rally serves next.
//   Doubles:
//     - If the serving side wins the rally, the same player keeps serving
//       (no partner switch within a single side's hold of service).
//     - If service passes to the receiving side, the partner who serves is
//       determined by parity of the receiving side's NEW score: even
//       (0, 2, 4, ...) → first-listed partner, odd → second-listed.
//
// Direct port of nextServerFor in app.jsx — keep behaviour byte-identical.
// `prevServerId` of null/undefined returns null — caller must have picked
// a starting server for this game first.
export function nextServerFor(
  format: string,
  prevServerId: string | null | undefined,
  winnerSide: 'A' | 'B',
  newScores: { a: number; b: number },
  teamA: WorkingTeam | undefined,
  teamB: WorkingTeam | undefined,
): string | null {
  if (!prevServerId) return null;
  if (format === 'singles') {
    const winningTeam = winnerSide === 'A' ? teamA : teamB;
    return winningTeam?.playerIds?.[0] || null;
  }
  // doubles
  const servingSide = teamSideForPlayer(prevServerId, teamA, teamB);
  if (servingSide === winnerSide) return prevServerId;
  const newServingTeam = winnerSide === 'A' ? teamA : teamB;
  const newScore = winnerSide === 'A' ? newScores.a : newScores.b;
  const idx = newScore % 2 === 0 ? 0 : 1;
  return newServingTeam?.playerIds?.[idx] || newServingTeam?.playerIds?.[0] || null;
}

export interface StandingsRow {
  teamId: string;
  team: WorkingTeam | undefined;
  played: number;
  won: number;
  lost: number;
  gamesFor: number;
  gamesAgainst: number;
  pointsFor: number;
  pointsAgainst: number;
}

export function computeStandings(
  group: WorkingGroup,
  teams: ReadonlyArray<WorkingTeam>,
  matches: Record<string, WorkingMatch>,
  rules?: Rules,
): StandingsRow[] {
  const rows: StandingsRow[] = group.teamIds.map((tid) => ({
    teamId: tid,
    team: teams.find((t) => t.id === tid),
    played: 0,
    won: 0,
    lost: 0,
    gamesFor: 0,
    gamesAgainst: 0,
    pointsFor: 0,
    pointsAgainst: 0,
  }));

  for (const matchId of group.matchIds) {
    const m = matches[matchId];
    if (!m) continue;
    const ms = computeMatchState(m.games, rules);
    if (!ms.complete) continue;
    const a = rows.find((r) => r.teamId === m.teamA);
    const b = rows.find((r) => r.teamId === m.teamB);
    if (!a || !b) continue;
    a.played++;
    b.played++;
    let aGames = 0;
    let bGames = 0;
    let aPts = 0;
    let bPts = 0;
    for (const g of m.games) {
      aPts += g.scoreA;
      bPts += g.scoreB;
      const w = gameWinner(g.scoreA, g.scoreB, rules);
      if (w === 'A') aGames++;
      if (w === 'B') bGames++;
    }
    a.gamesFor += aGames;
    a.gamesAgainst += bGames;
    b.gamesFor += bGames;
    b.gamesAgainst += aGames;
    a.pointsFor += aPts;
    a.pointsAgainst += bPts;
    b.pointsFor += bPts;
    b.pointsAgainst += aPts;
    if (ms.winner === 'A') {
      a.won++;
      b.lost++;
    } else {
      b.won++;
      a.lost++;
    }
  }

  rows.sort((x, y) => {
    if (y.won !== x.won) return y.won - x.won;
    const gd = (y.gamesFor - y.gamesAgainst) - (x.gamesFor - x.gamesAgainst);
    if (gd !== 0) return gd;
    return (y.pointsFor - y.pointsAgainst) - (x.pointsFor - x.pointsAgainst);
  });
  return rows;
}

export function allGroupsComplete(
  groups: ReadonlyArray<WorkingGroup>,
  matches: Record<string, WorkingMatch>,
  rules?: Rules,
): boolean {
  return groups.every((g) =>
    g.matchIds.every((mid) => {
      const m = matches[mid];
      return !!m && computeMatchState(m.games, rules).complete;
    }),
  );
}

export function buildRoundRobin(teamIds: ReadonlyArray<string>): { teamA: string; teamB: string }[] {
  const out: { teamA: string; teamB: string }[] = [];
  for (let i = 0; i < teamIds.length; i++) {
    for (let j = i + 1; j < teamIds.length; j++) {
      out.push({ teamA: teamIds[i], teamB: teamIds[j] });
    }
  }
  return out;
}

// Determine seeded knockout pairings based on group standings.
export function buildKnockoutSeeds(
  groups: ReadonlyArray<WorkingGroup>,
  teams: ReadonlyArray<WorkingTeam>,
  matches: Record<string, WorkingMatch>,
  format: FormatConfig,
  rules?: Rules,
): { teamA: string; teamB: string }[] {
  const seeds = groups.map((g) => computeStandings(g, teams, matches, rules).slice(0, format.advance));
  const G = groups.length;
  const N = format.advance;
  const pairs: { teamA: string; teamB: string }[] = [];

  if (G === 1 && N === 4) {
    pairs.push({ teamA: seeds[0][0].teamId, teamB: seeds[0][3].teamId });
    pairs.push({ teamA: seeds[0][1].teamId, teamB: seeds[0][2].teamId });
  } else if (G === 2 && N === 2) {
    pairs.push({ teamA: seeds[0][0].teamId, teamB: seeds[1][1].teamId });
    pairs.push({ teamA: seeds[1][0].teamId, teamB: seeds[0][1].teamId });
  } else if (G === 4 && N === 2) {
    pairs.push({ teamA: seeds[0][0].teamId, teamB: seeds[1][1].teamId });
    pairs.push({ teamA: seeds[2][0].teamId, teamB: seeds[3][1].teamId });
    pairs.push({ teamA: seeds[1][0].teamId, teamB: seeds[0][1].teamId });
    pairs.push({ teamA: seeds[3][0].teamId, teamB: seeds[2][1].teamId });
  }
  return pairs;
}
