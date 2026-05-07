// Human-readable JSON export. Different shape from the master state — this
// is the format the operator hands to a partner / archives at the end of the
// day. Direct port of buildExportData() / downloadJSON() from app.jsx.

import type { Player } from '../types';
import { countryCode, countryName } from './countries';
import { computeMatchState, computeStandings, DEFAULT_RULES, gameWinner, ROUND_LABELS } from './scoring';
import type { WorkingMatch, WorkingTeam, WorkingTournament } from './pack';

interface ExportPlayer {
  name: string;
  country?: string;
  countryName?: string;
  photo?: string;
}

function exportPlayer(team: WorkingTeam | undefined, roster: Record<string, Player> | undefined, idx: number): ExportPlayer {
  const id = team?.playerIds?.[idx];
  const p = id ? roster?.[id] : undefined;
  const name = p?.name || team?.players?.[idx] || 'Player';
  const code = countryCode(p?.country);
  const out: ExportPlayer = { name };
  if (code) {
    out.country = code;
    out.countryName = countryName(code);
  }
  if (p?.photo) out.photo = p.photo;
  return out;
}

function exportTeam(team: WorkingTeam | undefined, roster: Record<string, Player> | undefined) {
  const players = (team?.playerIds || []).map((_, i) => exportPlayer(team, roster, i));
  // Fallback for older tournaments that have player names but no IDs.
  if (players.length === 0 && Array.isArray(team?.players)) {
    return { seed: team?.seed, label: team?.label, players: (team?.players || []).map((name) => ({ name })) };
  }
  return { seed: team?.seed, label: team?.label, players };
}

function exportMatchObj(
  m: WorkingMatch,
  teams: ReadonlyArray<WorkingTeam>,
  roster: Record<string, Player> | undefined,
  rules: WorkingTournament['rules'] | undefined,
) {
  const a = teams.find((x) => x.id === m.teamA);
  const b = teams.find((x) => x.id === m.teamB);
  const ms = computeMatchState(m.games, rules);
  return {
    teamA: a?.label || 'TBD',
    teamB: b?.label || 'TBD',
    teamAPlayers: a ? (a.playerIds || []).map((_, i) => exportPlayer(a, roster, i)) : [],
    teamBPlayers: b ? (b.playerIds || []).map((_, i) => exportPlayer(b, roster, i)) : [],
    games: m.games.map((g) => {
      const w = gameWinner(g.scoreA, g.scoreB, rules);
      return {
        scoreA: g.scoreA,
        scoreB: g.scoreB,
        winner: w === 'A' ? 'teamA' : w === 'B' ? 'teamB' : null,
      };
    }),
    gamesWon: { teamA: ms.aWins, teamB: ms.bWins },
    complete: ms.complete,
    winner: ms.winner === 'A' ? a?.label : ms.winner === 'B' ? b?.label : null,
  };
}

export function buildExportData(t: WorkingTournament): unknown {
  const isDayMatch = t.type === 'dayMatch';
  const roster = t.roster || {};
  const rules = t.rules || DEFAULT_RULES;

  if (isDayMatch) {
    const match = Object.values(t.matches)[0];
    const teamA = t.teams.find((x) => x.id === match.teamA);
    const teamB = t.teams.find((x) => x.id === match.teamB);
    const ms = computeMatchState(match.games, rules);
    return {
      type: 'dayMatch',
      name: t.name,
      format: t.format,
      rules,
      createdAt: new Date(t.createdAt).toISOString(),
      updatedAt: new Date(t.updatedAt).toISOString(),
      complete: ms.complete,
      teamA: exportTeam(teamA, roster),
      teamB: exportTeam(teamB, roster),
      games: match.games.map((g) => {
        const w = gameWinner(g.scoreA, g.scoreB, rules);
        return {
          scoreA: g.scoreA,
          scoreB: g.scoreB,
          winner: w === 'A' ? 'teamA' : w === 'B' ? 'teamB' : null,
        };
      }),
      gamesWon: { teamA: ms.aWins, teamB: ms.bWins },
      winner: ms.winner === 'A' ? teamA?.label : ms.winner === 'B' ? teamB?.label : null,
    };
  }

  const champion = t.championId ? t.teams.find((x) => x.id === t.championId) : null;
  return {
    type: 'tournament',
    name: t.name,
    format: t.format,
    teamCount: t.teamCount,
    status: t.status,
    rules,
    createdAt: new Date(t.createdAt).toISOString(),
    updatedAt: new Date(t.updatedAt).toISOString(),
    champion: champion ? champion.label : null,
    teams: t.teams.map((team) => exportTeam(team, roster)),
    groups: t.groups.map((g) => {
      const standings = computeStandings(g, t.teams, t.matches, rules);
      return {
        name: g.name,
        standings: standings.map((s, idx) => ({
          rank: idx + 1,
          team: s.team?.label,
          played: s.played,
          won: s.won,
          lost: s.lost,
          gamesFor: s.gamesFor,
          gamesAgainst: s.gamesAgainst,
          gameDifference: s.gamesFor - s.gamesAgainst,
          pointsFor: s.pointsFor,
          pointsAgainst: s.pointsAgainst,
          pointDifference: s.pointsFor - s.pointsAgainst,
        })),
        matches: g.matchIds.map((mid) => exportMatchObj(t.matches[mid], t.teams, roster, rules)),
      };
    }),
    bracket: t.bracket.rounds.reduce<Record<string, unknown[]>>((acc, r) => {
      const ids = t.bracket.matchesByRound[r] || [];
      acc[ROUND_LABELS[r] || r] = ids.map((mid) => exportMatchObj(t.matches[mid], t.teams, roster, rules));
      return acc;
    }, {}),
  };
}

export function downloadJSON(data: unknown, filename: string): void {
  try {
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = filename;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 100);
  } catch (e) {
    console.error('Download failed', e);
    alert('Could not download JSON.');
  }
}

function safeFilename(name: string | null | undefined): string {
  return (name || 'match').replace(/[^a-z0-9-_]+/gi, '-').replace(/^-+|-+$/g, '').toLowerCase() || 'match';
}

export function exportTournament(t: WorkingTournament): void {
  const data = buildExportData(t);
  const date = new Date(t.updatedAt).toISOString().slice(0, 10);
  const fname = `${safeFilename(t.name)}-${date}.json`;
  downloadJSON(data, fname);
}
