// One-time generator. Run with: node generate-fixtures.mjs
// Writes v1.input/expected and v2.input/expected JSON files into this folder.
//
// The migration code below is a verbatim copy of server.js's relevant
// helpers (DEFAULT_RULES, expandCountry, normalizePlayers, precomputeMatch,
// computeLive/sortMatchOrder, v1NormalizeMatch, v2NormalizeMatch,
// buildTournamentSkeleton, migrateV1ToV3, migrateV2ToV3). Re-paste from
// server.js if those change.

import { writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const __dirname = dirname(fileURLToPath(import.meta.url));

// ----------- Stubbed clock for deterministic migrations -----------
const FIXED_NOW = 1778100000000;
const _origNow = Date.now;
Date.now = () => FIXED_NOW;

// ----------- Verbatim port of server.js helpers -----------

const DEFAULT_RULES = { pointsToWin: 21, pointsCap: 30, gamesToWin: 2 };
const ROUND_LABEL = { QF: 'Quarter-final', SF: 'Semi-final', F: 'Final' };

const COUNTRY_NAMES = {
  IN: 'India', CN: 'China', MY: 'Malaysia', ID: 'Indonesia', JP: 'Japan',
  KR: 'South Korea', TH: 'Thailand', TW: 'Chinese Taipei', HK: 'Hong Kong',
  SG: 'Singapore', VN: 'Vietnam', PH: 'Philippines', PK: 'Pakistan',
  BD: 'Bangladesh', LK: 'Sri Lanka', NP: 'Nepal', AE: 'United Arab Emirates',
  SA: 'Saudi Arabia', IL: 'Israel', IR: 'Iran', TR: 'Türkiye', EG: 'Egypt',
  NG: 'Nigeria', ZA: 'South Africa', DK: 'Denmark', GB: 'United Kingdom',
  FR: 'France', DE: 'Germany', ES: 'Spain', NL: 'Netherlands', IT: 'Italy',
  SE: 'Sweden', NO: 'Norway', FI: 'Finland', PL: 'Poland', RU: 'Russia',
  US: 'United States', CA: 'Canada', MX: 'Mexico', BR: 'Brazil',
  AR: 'Argentina', AU: 'Australia', NZ: 'New Zealand',
};
function countryName(code) {
  if (!code) return '';
  return COUNTRY_NAMES[String(code).toUpperCase()] || code;
}
function expandCountry(input) {
  if (!input) return null;
  if (typeof input === 'string') {
    const code = input.trim().toUpperCase();
    if (!code) return null;
    return { code, name: countryName(code) };
  }
  if (typeof input === 'object') {
    const code = (input.code || '').toUpperCase();
    if (!code) return null;
    return { code, name: input.name || countryName(code) };
  }
  return null;
}
function normalizePlayers(playersDict) {
  if (!playersDict) return playersDict;
  for (const id of Object.keys(playersDict)) {
    const p = playersDict[id];
    if (!p) continue;
    if (p.country === undefined || p.country === null || p.country === '') {
      p.country = null;
      continue;
    }
    p.country = expandCountry(p.country);
  }
  return playersDict;
}

const EMPTY_STATE = () => ({
  meta: { version: 3, updatedAt: null, defaults: { ...DEFAULT_RULES } },
  live: { currentMatchId: null, nextMatchId: null },
  players: {},
  tournaments: {},
  groups: {},
  matches: {},
});

function gameWinnerOf(scoreA, scoreB, rules) {
  const r = rules || DEFAULT_RULES;
  const max = Math.max(scoreA, scoreB);
  if (max >= r.pointsCap) return scoreA > scoreB ? 'teamA' : scoreA < scoreB ? 'teamB' : null;
  if (max >= r.pointsToWin && Math.abs(scoreA - scoreB) >= 2) return scoreA > scoreB ? 'teamA' : 'teamB';
  return null;
}
function validateRules(r) {
  if (!r || typeof r !== 'object') return 'invalid_body';
  const ptw = Number(r.pointsToWin), cap = Number(r.pointsCap), gtw = Number(r.gamesToWin);
  if (!Number.isInteger(ptw) || ptw < 1 || ptw > 99) return 'invalid_pointsToWin';
  if (!Number.isInteger(cap) || cap < ptw || cap > 999) return 'invalid_pointsCap';
  if (![1, 2, 3].includes(gtw)) return 'invalid_gamesToWin';
  return null;
}
function validRulesOr(candidate, fallback) {
  if (validateRules(candidate)) return { ...fallback };
  return {
    pointsToWin: Number(candidate.pointsToWin),
    pointsCap:   Number(candidate.pointsCap),
    gamesToWin:  Number(candidate.gamesToWin),
  };
}
function expandTeamForMatch(team, players) {
  if (!team) return null;
  const ids = team.playerIds || [];
  const names = team.playerNames || [];
  return {
    id: team.id, label: team.label, seed: team.seed,
    players: ids.map((pid, i) => {
      const p = players[pid];
      return p
        ? { id: p.id, name: p.name, country: p.country || '', photo: p.photo || '' }
        : { id: pid, name: names[i] || '', country: '', photo: '' };
    }),
  };
}
function stageLabelFor(stage, groupId, round, slot, tournament, groupsDict) {
  if (stage === 'dayMatch') return 'Quick Match';
  if (stage === 'group') {
    const g = groupId && groupsDict && groupsDict[groupId];
    if (g && g.name) return g.name;
    return 'Group';
  }
  if (stage === 'knockout') {
    const label = ROUND_LABEL[round] || round || 'Knockout';
    if (round === 'F') return label;
    return typeof slot === 'number' ? `${label} ${slot + 1}` : label;
  }
  return '';
}
function precomputeMatch(input, tournament, players, groupsDict, prev) {
  const rules = (tournament && tournament.rules) || DEFAULT_RULES;
  const teams = (tournament && tournament.teams) || [];
  const a = teams.find(x => x.id === input.teamAId);
  const b = teams.find(x => x.id === input.teamBId);
  const teamA = expandTeamForMatch(a || { id: input.teamAId, label: input.teamALabel, playerIds: [], playerNames: [] }, players);
  const teamB = expandTeamForMatch(b || { id: input.teamBId, label: input.teamBLabel, playerIds: [], playerNames: [] }, players);

  const rawGames = Array.isArray(input.games) && input.games.length
    ? input.games
    : [{ scoreA: 0, scoreB: 0 }];
  const games = rawGames.map(g => {
    const w = gameWinnerOf(g.scoreA || 0, g.scoreB || 0, rules);
    const servers = Array.isArray(g.servers) ? g.servers.slice() : [];
    return { scoreA: g.scoreA || 0, scoreB: g.scoreB || 0, winner: w, servers };
  });
  let gamesWonA = 0, gamesWonB = 0, lastDecidedIdx = -1;
  for (let i = 0; i < games.length; i++) {
    if (games[i].winner === 'teamA') { gamesWonA++; lastDecidedIdx = i; }
    else if (games[i].winner === 'teamB') { gamesWonB++; lastDecidedIdx = i; }
  }
  const gamesToWin = rules.gamesToWin;
  const complete = gamesWonA >= gamesToWin || gamesWonB >= gamesToWin;
  const winnerTeamId = complete ? (gamesWonA > gamesWonB ? teamA.id : teamB.id) : null;
  const winnerLabel = complete ? (gamesWonA > gamesWonB ? teamA.label : teamB.label) : null;
  const currentGameIdx = complete ? games.length - 1 : Math.min(games.length - 1, lastDecidedIdx + 1);
  const cg = games[currentGameIdx] || { scoreA: 0, scoreB: 0 };
  const stage = input.stage || 'group';
  const stageLabel = stageLabelFor(stage, input.groupId, input.round, input.slot, tournament, groupsDict);
  const out = {
    id: input.id,
    tournamentId: tournament ? tournament.id : input.tournamentId,
    tournamentName: tournament ? tournament.name : (input.tournamentName || null),
    stage, stageLabel, teamA, teamB, games,
    currentGame: { index: currentGameIdx, scoreA: cg.scoreA, scoreB: cg.scoreB },
    gamesWonA, gamesWonB, complete, winnerTeamId, winnerLabel,
    servingPlayerId: input.servingPlayerId || null,
    createdAt: input.createdAt || (prev && prev.createdAt) || Date.now(),
    updatedAt: input.updatedAt || Date.now(),
  };
  if (input.groupId) out.groupId = input.groupId;
  if (input.round) out.round = input.round;
  if (typeof input.slot === 'number') out.slot = input.slot;
  return out;
}

function sortMatchOrder(a, b, ref) {
  const aSame = ref && a.tournamentId === ref.tournamentId ? 0 : 1;
  const bSame = ref && b.tournamentId === ref.tournamentId ? 0 : 1;
  if (aSame !== bSame) return aSame - bSame;
  const stageRank = { group: 0, dayMatch: 1, knockout: 2 };
  const sa = stageRank[a.stage] ?? 3;
  const sb = stageRank[b.stage] ?? 3;
  if (sa !== sb) return sa - sb;
  if (a.stage === 'knockout') {
    const rr = { QF: 0, SF: 1, F: 2 };
    const ra = rr[a.round] ?? 99;
    const rb = rr[b.round] ?? 99;
    if (ra !== rb) return ra - rb;
    return (a.slot || 0) - (b.slot || 0);
  }
  if (a.groupId !== b.groupId) return (a.groupId || '').localeCompare(b.groupId || '');
  return (a.createdAt || 0) - (b.createdAt || 0);
}
function computeLive(state) {
  const all = Object.values(state.matches || {});
  const sorted = all.slice().sort((x, y) => (y.updatedAt || 0) - (x.updatedAt || 0));
  const incomplete = sorted.find(m => !m.complete);
  const currentId = (incomplete || sorted[0])?.id || null;
  let nextId = null;
  if (currentId) {
    const cur = state.matches[currentId];
    const ranked = all.filter(m => m.id !== currentId && !m.complete).sort((x, y) => sortMatchOrder(x, y, cur));
    nextId = ranked[0]?.id || null;
  }
  return { currentMatchId: currentId, nextMatchId: nextId };
}

function v2NormalizeMatch(m) {
  return {
    id: m.id,
    teamAId: m.teamA?.id, teamBId: m.teamB?.id,
    teamALabel: m.teamA?.label, teamBLabel: m.teamB?.label,
    games: (m.games || []).map(g => ({ scoreA: g.scoreA || 0, scoreB: g.scoreB || 0 })),
    stage: m.stage || 'group',
    groupId: m.groupId, round: m.round, slot: m.slot,
    createdAt: m.createdAt, updatedAt: m.updatedAt,
  };
}
function v1NormalizeMatch(m, stage, extra) {
  return {
    id: m.id,
    teamAId: m.teamAId, teamBId: m.teamBId,
    teamALabel: m.teamALabel, teamBLabel: m.teamBLabel,
    games: (m.games || []).map(g => ({ scoreA: g.scoreA || 0, scoreB: g.scoreB || 0 })),
    stage,
    ...(extra || {}),
  };
}

function buildTournamentSkeleton(t, groupsForT) {
  const isDayMatch = t.type === 'dayMatch';
  const out = {
    id: t.id, name: t.name, type: t.type || 'tournament', format: t.format,
    status: t.status, rules: t.rules || DEFAULT_RULES,
    teams: (t.teams || []).map(team => ({
      id: team.id, seed: team.seed, label: team.label,
      playerIds: team.playerIds || [], playerNames: team.playerNames || [],
    })),
    createdAt: t.createdAt, updatedAt: t.updatedAt,
  };
  if (!isDayMatch) {
    out.teamCount = t.teamCount;
    out.groupIds = (groupsForT || []).map(g => g.id);
    if (t.bracket && Array.isArray(t.bracket.rounds)) {
      const ids = t.bracket.matchIdsByRound || t.bracket.matchesByRound || {};
      const matchIdsByRound = {};
      for (const r of t.bracket.rounds) {
        const arr = ids[r] || [];
        matchIdsByRound[r] = arr.map(x => (typeof x === 'string' ? x : x.id));
      }
      const knockoutStarted = Object.values(matchIdsByRound).some(a => a.length);
      if (knockoutStarted) out.bracket = { rounds: t.bracket.rounds, matchIdsByRound };
    }
  }
  if (isDayMatch) {
    out.matchIds = t.matchIds || [];
  } else {
    const ids = [];
    for (const g of (groupsForT || [])) ids.push(...(g.matchIds || []));
    if (out.bracket) for (const r of out.bracket.rounds) ids.push(...(out.bracket.matchIdsByRound[r] || []));
    out.matchIds = ids;
  }
  if (t.champion) out.champion = t.champion;
  else if (t.championTeamId) {
    const champ = (t.teams || []).find(x => x.id === t.championTeamId);
    if (champ) out.champion = { teamId: champ.id, label: champ.label };
  }
  return out;
}
function migrateV2ToV3(v2) {
  const players = (v2.players && typeof v2.players === 'object') ? v2.players : {};
  const tournamentsArr = Array.isArray(v2.tournaments) ? v2.tournaments : [];
  const state = EMPTY_STATE();
  state.players = players;
  normalizePlayers(state.players);
  for (const t of tournamentsArr) {
    const groupsForT = (t.groups || []).map((g, i) => ({
      id: g.id, tournamentId: t.id, name: g.name || `Group ${String.fromCharCode(65 + i)}`,
      index: i, teamIds: g.teamIds || [], matchIds: g.matchIds || [],
    }));
    for (const g of groupsForT) state.groups[g.id] = g;
    const newT = buildTournamentSkeleton(t, groupsForT);
    state.tournaments[t.id] = newT;
    const groupsDict = Object.fromEntries(groupsForT.map(g => [g.id, g]));
    const v2Matches = v2.matches || {};
    for (const mid of (newT.matchIds)) {
      const v2m = v2Matches[mid];
      if (!v2m) continue;
      const thin = v2NormalizeMatch(v2m);
      state.matches[mid] = precomputeMatch(thin, newT, players, groupsDict, null);
    }
  }
  state.live = computeLive(state);
  return state;
}
function migrateV1ToV3(v1) {
  const players = (v1.players && typeof v1.players === 'object') ? v1.players : {};
  const state = EMPTY_STATE();
  state.players = players;
  normalizePlayers(state.players);
  for (const t of (v1.tournaments || [])) {
    const isDayMatch = t.type === 'dayMatch';
    const groupsForT = [];
    const allMatchIds = [];
    const groupsDict = {};
    for (let gi = 0; gi < (t.groups || []).length; gi++) {
      const g = t.groups[gi];
      const newG = {
        id: g.id, tournamentId: t.id, name: g.name || `Group ${String.fromCharCode(65 + gi)}`,
        index: gi, teamIds: g.teamIds || [], matchIds: (g.matches || []).map(m => m.id),
      };
      groupsForT.push(newG);
      groupsDict[newG.id] = newG;
      state.groups[newG.id] = newG;
      for (const m of g.matches || []) allMatchIds.push(m.id);
    }
    const rounds = (t.bracket && Array.isArray(t.bracket.rounds)) ? t.bracket.rounds : [];
    const matchIdsByRound = {};
    for (const round of rounds) {
      const arr = (t.bracket?.matchesByRound?.[round]) || [];
      const ids = arr.map(m => m.id);
      matchIdsByRound[round] = ids;
      for (const id of ids) allMatchIds.push(id);
    }
    const synthetic = {
      ...t, groups: groupsForT, matchIds: allMatchIds,
      groupIds: groupsForT.map(g => g.id),
      bracket: Object.values(matchIdsByRound).some(a => a.length) ? { rounds, matchIdsByRound } : null,
    };
    const newT = buildTournamentSkeleton(synthetic, groupsForT);
    state.tournaments[t.id] = newT;
    for (const g of (t.groups || [])) {
      for (const m of (g.matches || [])) {
        const thin = v1NormalizeMatch(m, isDayMatch ? 'dayMatch' : 'group', isDayMatch ? null : { groupId: g.id });
        state.matches[m.id] = precomputeMatch(thin, newT, players, groupsDict, null);
      }
    }
    for (const round of rounds) {
      for (const m of ((t.bracket?.matchesByRound?.[round]) || [])) {
        const thin = v1NormalizeMatch(m, 'knockout', { round, slot: m.slot });
        state.matches[m.id] = precomputeMatch(thin, newT, players, groupsDict, null);
      }
    }
  }
  state.live = computeLive(state);
  return state;
}

// ----------- Hand-crafted fixtures -----------

const v1Input = {
  version: 1,
  players: {
    p_one: { id: 'p_one', name: 'One',   country: 'IN',                            photo: '', createdAt: '2026-01-01T00:00:00.000Z' },
    p_two: { id: 'p_two', name: 'Two',   country: { code: 'CN', name: 'China' },   photo: '', createdAt: '2026-01-01T00:00:00.000Z' },
    p_thr: { id: 'p_thr', name: 'Three', country: 'JP',                            photo: '', createdAt: '2026-01-01T00:00:00.000Z' },
    p_fou: { id: 'p_fou', name: 'Four',  country: 'KR',                            photo: '', createdAt: '2026-01-01T00:00:00.000Z' },
  },
  tournaments: [
    {
      id: 'trn_v1', name: 'V1 Tournament', type: 'tournament', format: 'singles', teamCount: 4, status: 'live',
      rules: { pointsToWin: 21, pointsCap: 30, gamesToWin: 2 },
      teams: [
        { id: 'tm_a', seed: 1, label: 'One',   playerIds: ['p_one'], playerNames: ['One']   },
        { id: 'tm_b', seed: 2, label: 'Two',   playerIds: ['p_two'], playerNames: ['Two']   },
        { id: 'tm_c', seed: 3, label: 'Three', playerIds: ['p_thr'], playerNames: ['Three'] },
        { id: 'tm_d', seed: 4, label: 'Four',  playerIds: ['p_fou'], playerNames: ['Four']  },
      ],
      groups: [
        { id: 'g_one', name: 'Group A', teamIds: ['tm_a', 'tm_b'], matches: [
          { id: 'm_g1', teamAId: 'tm_a', teamBId: 'tm_b', teamALabel: 'One',   teamBLabel: 'Two',  games: [{ scoreA: 21, scoreB: 19 }, { scoreA: 21, scoreB: 18 }] },
        ]},
        { id: 'g_two', name: 'Group B', teamIds: ['tm_c', 'tm_d'], matches: [
          { id: 'm_g2', teamAId: 'tm_c', teamBId: 'tm_d', teamALabel: 'Three', teamBLabel: 'Four', games: [{ scoreA: 15, scoreB: 21 }, { scoreA: 21, scoreB: 17 }, { scoreA: 23, scoreB: 25 }] },
        ]},
      ],
      bracket: { rounds: ['F'], matchesByRound: {
        F: [
          { id: 'm_f', teamAId: 'tm_a', teamBId: 'tm_d', teamALabel: 'One', teamBLabel: 'Four', slot: 0, games: [{ scoreA: 21, scoreB: 18 }, { scoreA: 19, scoreB: 21 }, { scoreA: 21, scoreB: 15 }] },
        ],
      }},
      createdAt: 1700000000000, updatedAt: 1700100000000,
    },
  ],
};

const v2Input = {
  meta: { version: 2, updatedAt: '2026-01-02T00:00:00.000Z' },
  players: {
    p_x: { id: 'p_x', name: 'X', country: 'IN', photo: '', createdAt: '2026-01-01T00:00:00.000Z' },
    p_y: { id: 'p_y', name: 'Y', country: 'CN', photo: '', createdAt: '2026-01-01T00:00:00.000Z' },
  },
  tournaments: [
    {
      id: 'trn_v2', name: 'V2 Quick Match', type: 'dayMatch', format: 'singles', status: 'live',
      rules: { pointsToWin: 21, pointsCap: 30, gamesToWin: 2 },
      teams: [
        { id: 'tm_l', seed: 1, label: 'Left',  playerIds: ['p_x'], playerNames: ['X'] },
        { id: 'tm_r', seed: 2, label: 'Right', playerIds: ['p_y'], playerNames: ['Y'] },
      ],
      matchIds: ['m_v2_1'],
      createdAt: 1700200000000, updatedAt: 1700300000000,
    },
  ],
  matches: {
    m_v2_1: {
      id: 'm_v2_1', tournamentId: 'trn_v2', stage: 'dayMatch',
      teamA: { id: 'tm_l', label: 'Left',  playerIds: ['p_x'], playerNames: ['X'] },
      teamB: { id: 'tm_r', label: 'Right', playerIds: ['p_y'], playerNames: ['Y'] },
      games: [{ scoreA: 21, scoreB: 18 }, { scoreA: 19, scoreB: 21 }, { scoreA: 21, scoreB: 15 }],
      createdAt: 1700400000000, updatedAt: 1700500000000,
    },
  },
};

// Deep-clone the inputs before migrating, since both migrations mutate
// the players dict via normalizePlayers.
const v1InputClone = JSON.parse(JSON.stringify(v1Input));
const v2InputClone = JSON.parse(JSON.stringify(v2Input));
const v1Expected = migrateV1ToV3(v1InputClone);
const v2Expected = migrateV2ToV3(v2InputClone);

writeFileSync(join(__dirname, 'v1.input.json'),    JSON.stringify(v1Input,    null, 2));
writeFileSync(join(__dirname, 'v1.expected.json'), JSON.stringify(v1Expected, null, 2));
writeFileSync(join(__dirname, 'v2.input.json'),    JSON.stringify(v2Input,    null, 2));
writeFileSync(join(__dirname, 'v2.expected.json'), JSON.stringify(v2Expected, null, 2));

Date.now = _origNow;
console.log('Wrote v1/v2 input + expected fixtures with FIXED_NOW =', FIXED_NOW);
