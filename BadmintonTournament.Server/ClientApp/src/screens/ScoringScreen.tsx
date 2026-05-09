import { ArrowRight, Award, ChevronLeft, Crown, Download, RotateCcw } from 'lucide-react';
import { useEffect, useState } from 'react';
import { photoAssetUrl } from '../api';
import { Avatar } from '../components/Avatar';
import { Flag } from '../components/Flag';
import { LiveIndicator } from '../components/LiveIndicator';
import { ShuttleIcon } from '../components/ShuttleIcon';
import { countryCode } from '../lib/countries';
import { exportTournament } from '../lib/export';
import type { WorkingTeam, WorkingTournament } from '../lib/pack';
import { computeMatchState, gameWinner, nextServerFor, ROUND_LABELS, undoLastRally } from '../lib/scoring';
import { saveTournament, tournamentFromState } from '../lib/storage';
import type { LiveStatus } from '../realtime';
import type { MasterState, Player } from '../types';

interface Props {
  tournamentId: string;
  matchId: string;
  state: MasterState | null;
  liveStatus: LiveStatus;
  // Lifted from App: true when the server is offline (or has been
  // `connecting` past CONNECTING_LOCK_AFTER_MS). Drives the disabled
  // state on every interactive control on this screen — taps to score,
  // undo, manual server override, start-next-game, and the
  // initial-server picker overlay. When locked, persist() would fail
  // anyway and the local state mutation never commits; the disabled UI
  // is the operator-visible explanation.
  controlsLocked: boolean;
  onBack: () => void;
}

// Resolve a team's player ids against the roster. Falls back to inline
// stubs (using team.players[i] for the name) when a player isn't on file
// — same shape PlayerStrip uses, factored out so the picker overlay can
// reuse it.
function resolveTeamPlayers(team: WorkingTeam | undefined, roster: Record<string, Player> | undefined): Player[] {
  const ids = team?.playerIds || [];
  return ids.map((id, i) => {
    const p = roster?.[id];
    if (p) return p;
    return { id, name: team?.players?.[i] || 'Player', country: null, photo: '', createdAt: null } as Player;
  });
}

export function ScoringScreen({ tournamentId, matchId, state, liveStatus, controlsLocked, onBack }: Props) {
  // Local mirror so taps feel instant. We persist (await save) before
  // committing the local state — same as Node — but the SignalR refetch
  // that follows reuses the "fresher local wins" guard so a slow round-trip
  // never overwrites a more-recent local update.
  const [tournament, setTournament] = useState<WorkingTournament | null>(null);

  useEffect(() => {
    if (!state) return;
    const t = tournamentFromState(state, tournamentId);
    if (!t) return;
    setTournament((prev) => {
      if (prev && prev.updatedAt && t.updatedAt && t.updatedAt < prev.updatedAt) return prev;
      return t;
    });
  }, [state, tournamentId]);

  const persist = async (updated: WorkingTournament) => {
    // For day matches, derive status from match completion.
    if (updated.type === 'dayMatch') {
      const m = Object.values(updated.matches)[0];
      const ms = computeMatchState(m.games, updated.rules);
      if (ms.complete) {
        updated.status = 'complete';
        updated.championId = ms.winner === 'A' ? m.teamA : m.teamB;
      } else {
        updated.status = 'live';
        updated.championId = null;
      }
    }
    await saveTournament(updated);
    setTournament(updated);
  };

  if (!tournament) {
    return <div className="max-w-5xl mx-auto px-6 py-16 font-mono text-sm text-ink-muted">Loading…</div>;
  }

  const match = tournament.matches[matchId];
  if (!match) {
    return <div className="max-w-5xl mx-auto px-6 py-16 font-mono text-sm text-ink-muted">Match not found.</div>;
  }
  const teamA = tournament.teams.find((x) => x.id === match.teamA);
  const teamB = tournament.teams.find((x) => x.id === match.teamB);

  const ms = computeMatchState(match.games, tournament.rules);
  const lastIdx = match.games.length - 1;
  const lastGame = match.games[lastIdx];
  const lastGameWinnerSide = gameWinner(lastGame.scoreA, lastGame.scoreB, tournament.rules);
  const awaitingNextGame = !ms.complete && lastGameWinnerSide !== null;
  const currentGameIdx = ms.complete ? lastIdx : ms.lastCompleteIdx + 1;
  const currentGame = match.games[currentGameIdx] || { scoreA: 0, scoreB: 0 };
  const currentGameWinner = gameWinner(currentGame.scoreA, currentGame.scoreB, tournament.rules);

  const addPoint = async (side: 'A' | 'B') => {
    // Defense in depth — the score panels are rendered with `disabled`
    // when controlsLocked, so this branch shouldn't fire under normal
    // user interaction. Catches programmatic / accessibility-tooling
    // clicks that bypass the disabled attribute.
    if (controlsLocked) return;
    if (ms.complete) return;
    if (currentGameWinner) return;
    if (awaitingNextGame) return;
    // Hard-stop: a starting server must be picked before any rally can be
    // scored. UI shows the picker overlay covering the score area while
    // this is null; this guard is the belt to that suspenders.
    if (!match.servingPlayerId) return;
    const newScores = side === 'A'
      ? { a: currentGame.scoreA + 1, b: currentGame.scoreB }
      : { a: currentGame.scoreA, b: currentGame.scoreB + 1 };
    const games = match.games.map((g, i) => {
      if (i !== currentGameIdx) return g;
      // Append the *pre-rally* server and the scoring side to this game's
      // logs so undo can restore both 1:1 without re-deriving anything.
      // servers[] and scorers[] stay in lockstep (one entry per rally).
      const servers = (g.servers || []).concat(match.servingPlayerId!);
      const scorers = (g.scorers || []).concat(side);
      return side === 'A'
        ? { ...g, scoreA: g.scoreA + 1, servers, scorers }
        : { ...g, scoreB: g.scoreB + 1, servers, scorers };
    });
    const newServingPlayerId = nextServerFor(
      tournament.format,
      match.servingPlayerId,
      side,
      newScores,
      teamA,
      teamB,
    );
    const updated: WorkingTournament = {
      ...tournament,
      matches: { ...tournament.matches, [matchId]: { ...match, games, servingPlayerId: newServingPlayerId } },
      updatedAt: Date.now(),
    };
    await persist(updated);
  };

  const undoPoint = async () => {
    if (controlsLocked) return;
    let games = [...match.games];
    let restoredServer: string | null = match.servingPlayerId;
    for (let i = games.length - 1; i >= 0; i--) {
      if (games[i].scoreA + games[i].scoreB > 0) {
        // undoLastRally is the pure decrement+pop logic — uses the
        // recorded scorers[] when present, falls back to deriving from
        // servers + servingPlayerId for legacy games. Lifted out of the
        // component so it's covered by the regression test for the
        // A=4,B=1 → undo bug.
        const result = undoLastRally(games[i], match.servingPlayerId, teamA, teamB);
        if (!result) break;
        if (result.restoredServerId !== null) restoredServer = result.restoredServerId;
        games[i] = { ...games[i], ...result.game };
        // If we're on a game that was just empty (added by next-game), drop it.
        if (i === games.length - 1 && i > 0 && games[i].scoreA === 0 && games[i].scoreB === 0) {
          games = games.slice(0, -1);
        }
        break;
      }
    }
    const updated: WorkingTournament = {
      ...tournament,
      matches: { ...tournament.matches, [matchId]: { ...match, games, servingPlayerId: restoredServer } },
      updatedAt: Date.now(),
    };
    await persist(updated);
  };

  const startNextGame = async () => {
    if (controlsLocked) return;
    if (ms.complete) return;
    if (!awaitingNextGame && !currentGameWinner) return;
    // Reset service: operator picks a fresh starting server for the new game.
    const games = [...match.games, { scoreA: 0, scoreB: 0, servers: [], scorers: [] }];
    const updated: WorkingTournament = {
      ...tournament,
      matches: { ...tournament.matches, [matchId]: { ...match, games, servingPlayerId: null } },
      updatedAt: Date.now(),
    };
    await persist(updated);
  };

  // Operator override — also used for the initial pick at the start of a
  // game. Clearing (passing null) is supported so the picker overlay can
  // re-appear if the operator wants to undo their pick.
  const setServer = async (playerId: string | null) => {
    if (controlsLocked) return;
    if (ms.complete) return;
    if (match.servingPlayerId === playerId) return;
    const updated: WorkingTournament = {
      ...tournament,
      matches: { ...tournament.matches, [matchId]: { ...match, servingPlayerId: playerId } },
      updatedAt: Date.now(),
    };
    await persist(updated);
  };

  const liveMs = computeMatchState(match.games, tournament.rules);
  const aLeading = currentGame.scoreA > currentGame.scoreB;
  const bLeading = currentGame.scoreB > currentGame.scoreA;

  const gamePips = match.games.map((g, i) => {
    const w = gameWinner(g.scoreA, g.scoreB, tournament.rules);
    return { idx: i, w, scoreA: g.scoreA, scoreB: g.scoreB, isCurrent: i === currentGameIdx };
  });

  const stageLabel =
    tournament.type === 'dayMatch'
      ? 'Quick Match'
      : match.stage === 'group'
        ? `Group · ${tournament.groups.find((g) => g.id === match.groupId)?.name || ''}`
        : ROUND_LABELS[match.round || ''] || '';

  return (
    <div className="h-screen overflow-hidden flex flex-col court-bg">
      {/* Top bar */}
      <div className="shrink-0 border-b-2 border-ink px-5 md:px-10 py-3 md:py-4 flex items-center justify-between gap-2 bg-bg">
        <button onClick={onBack} className="flex items-center gap-1.5 font-mono text-xs uppercase tracking-widest hover:text-live">
          <ChevronLeft className="w-4 h-4" /> Back
        </button>
        <div className="flex items-center gap-3 min-w-0">
          <span className="hidden sm:block font-mono text-[10px] md:text-xs uppercase tracking-[0.25em] text-ink-muted truncate">
            {stageLabel}
          </span>
          {/* Always visible — the full-width red banner from App.tsx
              already covers the offline case prominently, but the chip
              gives operators a continuous green/yellow indicator for
              live and connecting states without dominating the
              layout. Mobile gets the chip too. */}
          <LiveIndicator status={liveStatus} />
        </div>
        <div className="flex items-center gap-2">
          <button
            onClick={() => exportTournament(tournament)}
            className="flex items-center gap-1.5 font-mono text-xs uppercase tracking-widest hover:text-live"
            title="Download JSON"
          >
            <Download className="w-4 h-4" /> <span className="hidden sm:inline">JSON</span>
          </button>
          <button
            onClick={undoPoint}
            disabled={controlsLocked}
            className="flex items-center gap-1.5 font-mono text-xs uppercase tracking-widest hover:text-live disabled:opacity-50 disabled:cursor-not-allowed disabled:hover:text-current"
            title={controlsLocked ? 'Server offline — controls locked' : 'Undo last point'}
          >
            <RotateCcw className="w-4 h-4" /> <span className="hidden sm:inline">Undo</span>
          </button>
        </div>
      </div>

      {/* Game pips */}
      <div className="shrink-0 px-5 md:px-10 pt-3 md:pt-4 flex justify-center">
        <div className="inline-flex border-2 border-ink">
          {[0, 1, 2].map((i) => {
            const g = gamePips[i];
            return (
              <div
                key={i}
                className={`px-3 md:px-4 py-2 font-mono text-xs md:text-sm font-bold flex items-center gap-2 min-w-[70px] md:min-w-[88px] justify-center ${
                  i < 2 ? 'border-r-2 border-ink' : ''
                } ${g?.isCurrent && !liveMs.complete ? 'bg-court text-ink' : ''} ${g?.w ? 'bg-bg' : ''}`}
              >
                <span className="text-[10px] uppercase tracking-widest opacity-70">G{i + 1}</span>
                <span>{g ? `${g.scoreA}–${g.scoreB}` : '—'}</span>
              </div>
            );
          })}
        </div>
      </div>

      {/* Players */}
      <div className="shrink-0 px-5 md:px-10 mt-3 md:mt-4 grid grid-cols-2 gap-3 md:gap-6">
        <PlayerStrip team={teamA} roster={tournament.roster} label="Side A" side="A" gamesWon={liveMs.aWins} servingPlayerId={match.servingPlayerId} onPickServer={setServer} controlsLocked={controlsLocked} />
        <PlayerStrip team={teamB} roster={tournament.roster} label="Side B" side="B" gamesWon={liveMs.bWins} servingPlayerId={match.servingPlayerId} onPickServer={setServer} controlsLocked={controlsLocked} />
      </div>

      {/* Scores — fills remaining viewport height */}
      <div className="flex-1 min-h-0 flex items-stretch px-3 md:px-10 my-2 relative">
        <div className="grid grid-cols-2 gap-2 md:gap-4 w-full h-full">
          <ScoreSide
            score={currentGame.scoreA}
            leading={aLeading}
            disabled={controlsLocked || liveMs.complete || !!currentGameWinner || awaitingNextGame || !match.servingPlayerId}
            lockedByOffline={controlsLocked}
            onTap={() => addPoint('A')}
            isWinner={currentGameWinner === 'A'}
          />
          <ScoreSide
            score={currentGame.scoreB}
            leading={bLeading}
            disabled={controlsLocked || liveMs.complete || !!currentGameWinner || awaitingNextGame || !match.servingPlayerId}
            lockedByOffline={controlsLocked}
            onTap={() => addPoint('B')}
            isWinner={currentGameWinner === 'B'}
          />
        </div>
        <div className="pointer-events-none absolute inset-y-4 left-1/2 -translate-x-1/2 hidden md:flex items-center">
          <div
            className="bg-court text-ink font-mono text-[9px] uppercase tracking-[0.3em] font-bold px-1.5 py-1"
            style={{ writingMode: 'vertical-rl' }}
          >
            NET
          </div>
        </div>
        {/* Initial-server picker — covers the score area until the operator
         * commits to a starting server. Stays out of the way of PlayerStrip
         * and game pips so the operator can see who they're picking from. */}
        {!match.servingPlayerId && !liveMs.complete && !awaitingNextGame && !currentGameWinner && (
          <div className="absolute inset-0 z-10 flex items-center justify-center bg-bg/85 backdrop-blur-sm p-4 md:p-6">
            <div className="bg-surface border-2 border-ink p-5 md:p-6 max-w-md w-full slide-up">
              <h3 className="font-display text-2xl md:text-3xl font-black leading-none mb-1">Pick the starting server</h3>
              <p className="font-mono text-[10px] uppercase tracking-widest text-ink-muted mb-4">Game {currentGameIdx + 1}</p>
              <div className="grid gap-2">
                {([
                  { side: 'A' as const, team: teamA },
                  { side: 'B' as const, team: teamB },
                ]).flatMap(({ side, team }) =>
                  resolveTeamPlayers(team, tournament.roster).map((p) => (
                    <button
                      key={p.id}
                      type="button"
                      onClick={() => setServer(p.id)}
                      disabled={controlsLocked}
                      title={controlsLocked ? 'Server offline — controls locked' : ''}
                      className="border-2 border-ink p-3 text-left hover:bg-court hover:text-ink flex items-center gap-3 transition-colors disabled:opacity-50 disabled:cursor-not-allowed disabled:hover:bg-transparent disabled:hover:text-current"
                    >
                      <Avatar src={p.id ? photoAssetUrl(p.id) : null} name={p.name} size={40} />
                      <div className="flex-1 min-w-0">
                        <div className="font-display text-base md:text-lg font-semibold truncate">{p.name || 'Player'}</div>
                        <div className="font-mono text-[10px] uppercase tracking-widest opacity-70">Side {side}</div>
                      </div>
                      <ShuttleIcon size={18} />
                    </button>
                  ))
                )}
              </div>
            </div>
          </div>
        )}
      </div>

      {/* Bottom action bar */}
      <div className="shrink-0 border-t-2 border-ink px-5 md:px-10 py-3 md:py-4">
        {liveMs.complete ? (
          <div className="flex flex-col md:flex-row items-center justify-between gap-3">
            <div className="flex items-center gap-2">
              <Crown className="w-5 h-5" />
              <div>
                <div className="font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted">Match Complete</div>
                <div className="font-display text-lg md:text-xl font-semibold">
                  {(liveMs.winner === 'A' ? teamA : teamB)?.label} won {liveMs.aWins}–{liveMs.bWins}
                </div>
              </div>
            </div>
            <button
              onClick={onBack}
              className="bg-court text-ink hover:bg-accent hover:text-bg px-5 py-3 font-mono text-xs font-bold uppercase tracking-[0.25em] flex items-center gap-2"
            >
              Done <ArrowRight className="w-4 h-4" />
            </button>
          </div>
        ) : awaitingNextGame ? (
          <div className="flex flex-col md:flex-row items-center justify-between gap-3">
            <div>
              <div className="font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted">
                Game {lastIdx + 1} Won
              </div>
              <div className="font-display text-lg md:text-xl font-semibold">
                {(lastGameWinnerSide === 'A' ? teamA : teamB)?.label} · {lastGame.scoreA}–{lastGame.scoreB}
              </div>
            </div>
            <button
              onClick={startNextGame}
              disabled={controlsLocked}
              title={controlsLocked ? 'Server offline — controls locked' : ''}
              className="bg-court text-ink hover:bg-accent hover:text-bg px-5 py-3 font-mono text-xs font-bold uppercase tracking-[0.25em] flex items-center gap-2 disabled:opacity-50 disabled:cursor-not-allowed disabled:hover:bg-court disabled:hover:text-ink"
            >
              Start Game {lastIdx + 2} <ArrowRight className="w-4 h-4" />
            </button>
          </div>
        ) : currentGameWinner ? (
          <div className="flex flex-col md:flex-row items-center justify-between gap-3">
            <div>
              <div className="font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted">
                Game {currentGameIdx + 1} Won
              </div>
              <div className="font-display text-lg md:text-xl font-semibold">
                {(currentGameWinner === 'A' ? teamA : teamB)?.label} · {currentGame.scoreA}–{currentGame.scoreB}
              </div>
            </div>
            <button
              onClick={startNextGame}
              disabled={controlsLocked}
              title={controlsLocked ? 'Server offline — controls locked' : ''}
              className="bg-court text-ink hover:bg-accent hover:text-bg px-5 py-3 font-mono text-xs font-bold uppercase tracking-[0.25em] flex items-center gap-2 disabled:opacity-50 disabled:cursor-not-allowed disabled:hover:bg-court disabled:hover:text-ink"
            >
              Start Game {currentGameIdx + 2} <ArrowRight className="w-4 h-4" />
            </button>
          </div>
        ) : (
          <div className="flex items-center justify-between font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted">
            <span>Tap a side to add a point · 21pts · 2pt lead · cap 30</span>
            <span>{currentGame.scoreA + currentGame.scoreB} rallies</span>
          </div>
        )}
      </div>
    </div>
  );
}

function PlayerStrip({
  team,
  roster,
  label,
  side,
  gamesWon,
  servingPlayerId,
  onPickServer,
  controlsLocked,
}: {
  team: WorkingTeam | undefined;
  roster: Record<string, Player> | undefined;
  label: string;
  side: 'A' | 'B';
  gamesWon: number;
  servingPlayerId: string | null;
  onPickServer: (playerId: string) => void;
  controlsLocked: boolean;
}) {
  const players = resolveTeamPlayers(team, roster);
  const isA = side === 'A';
  const itemAlign = isA ? 'md:items-end' : 'md:items-start';
  const flexAlign = isA ? 'md:justify-end' : 'md:justify-start';
  const textAlign = isA ? 'md:text-right' : 'md:text-left';
  // Doubles needs per-player tap zones so the operator can override service
  // to either partner; singles collapses to one big name. Either way each
  // tap zone shows the shuttle when that player is the current server.
  const isDoubles = players.length > 1;
  const teamHasServer = players.some((p) => !!p.id && p.id === servingPlayerId);
  return (
    <div className={`flex flex-col items-center ${itemAlign} gap-2`}>
      <div className={`flex items-center gap-2 ${flexAlign}`}>
        {players.map((p, i) => {
          const isServing = !!p.id && p.id === servingPlayerId;
          return (
            <button
              key={p.id || i}
              type="button"
              onClick={() => p.id && onPickServer(p.id)}
              disabled={controlsLocked}
              title={controlsLocked ? 'Server offline — controls locked' : (p.id ? `Set ${p.name} as server` : '')}
              className={`relative shrink-0 cursor-pointer rounded-full transition-transform hover:scale-105 focus:outline-none focus:ring-2 focus:ring-accent disabled:opacity-50 disabled:cursor-not-allowed disabled:hover:scale-100 ${isServing ? 'ring-2 ring-accent ring-offset-2 ring-offset-bg' : ''}`}
            >
              <Avatar src={p.id ? photoAssetUrl(p.id) : null} name={p.name} size={56} />
              {isServing && (
                <span
                  className="absolute -top-1 -right-1 bg-accent text-bg rounded-full p-1 border-2 border-ink flex items-center justify-center"
                  title="Serving"
                >
                  <ShuttleIcon size={12} />
                </span>
              )}
            </button>
          );
        })}
      </div>
      <div className="font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted">{label}</div>
      {isDoubles ? (
        // For doubles, show each partner on its own tappable line so the
        // shuttle indicator and override target are unambiguous. The
        // per-partner names are the player identification on this side
        // — no separate team-label caption underneath (it was just the
        // joined partner names, redundant).
        <div className={`flex flex-col items-center ${itemAlign} gap-1`}>
          {players.map((p, i) => {
            const isServing = !!p.id && p.id === servingPlayerId;
            return (
              <button
                key={p.id || i}
                type="button"
                onClick={() => p.id && onPickServer(p.id)}
                disabled={controlsLocked}
                title={controlsLocked ? 'Server offline — controls locked' : (p.id ? `Set ${p.name} as server` : '')}
                className={`flex items-center gap-1.5 px-2 py-1 cursor-pointer transition-colors hover:bg-ink/10 disabled:opacity-50 disabled:cursor-not-allowed disabled:hover:bg-transparent ${isServing ? 'text-accent' : ''}`}
              >
                {isServing && <ShuttleIcon size={14} />}
                <span className="font-display text-base md:text-lg font-semibold leading-tight">{p.name || 'Player'}</span>
              </button>
            );
          })}
        </div>
      ) : (
        // Singles — one big tappable player name (with shuttle indicator
        // inline when this side is serving). Sourced from the resolved
        // player record so the data path matches doubles; team.label is
        // the same string in singles but rendering p.name keeps the
        // intent ("player name", not "team label") consistent.
        <button
          type="button"
          onClick={() => players[0]?.id && onPickServer(players[0].id)}
          disabled={controlsLocked}
          title={controlsLocked ? 'Server offline — controls locked' : (players[0]?.id ? `Set ${players[0].name} as server` : '')}
          className={`group inline-flex items-center gap-2 px-2 py-1 cursor-pointer transition-colors hover:bg-ink/10 disabled:opacity-50 disabled:cursor-not-allowed disabled:hover:bg-transparent ${textAlign}`}
        >
          {teamHasServer && <ShuttleIcon size={18} className="text-accent" />}
          <span className="font-display text-xl md:text-3xl font-semibold leading-tight break-words text-center">
            {players[0]?.name || 'Player'}
          </span>
        </button>
      )}
      {players.some((p) => countryCode(p.country)) && (
        <div className={`flex items-center gap-2 flex-wrap justify-center ${flexAlign}`}>
          {players.map((p, i) => {
            const code = countryCode(p.country);
            if (!code) return null;
            return (
              <span key={p.id || i} className="inline-flex items-center gap-1.5">
                <Flag code={code} size={20} />
                <span className="font-mono text-[10px] uppercase tracking-widest text-ink-muted">{code}</span>
              </span>
            );
          })}
        </div>
      )}
      {gamesWon > 0 && (
        <div className="font-mono text-[10px] uppercase tracking-widest text-ink">Games won · {gamesWon}</div>
      )}
    </div>
  );
}

function ScoreSide({
  score,
  leading,
  disabled,
  // Distinct from `disabled` because the score panel disables for many
  // reasons (match complete, current game already won, between games,
  // no starting server picked). Only the offline-lock case wants the
  // 50%-opacity / not-allowed-cursor "the system is unavailable"
  // treatment — the others have their own context (picker overlay,
  // completion banner) that already explains the state.
  lockedByOffline,
  onTap,
  isWinner,
}: {
  score: number;
  leading: boolean;
  disabled: boolean;
  lockedByOffline: boolean;
  onTap: () => void;
  isWinner: boolean;
}) {
  return (
    <button
      onClick={onTap}
      disabled={disabled}
      title={lockedByOffline ? 'Server offline — controls locked' : ''}
      className={`relative w-full h-full flex items-center justify-center transition-colors border-2 border-ink ${
        disabled ? 'cursor-default' : 'active:bg-accent active:text-bg hover:bg-court hover:text-ink'
      } ${
        lockedByOffline ? 'opacity-50 cursor-not-allowed' : ''
      } ${
        isWinner ? 'bg-accent text-bg' : leading ? 'bg-surface-2 text-ink' : 'bg-bg text-ink'
      }`}
    >
      <div key={score} className="pop">
        {/* Numerals scale with the score area's viewport-height share so the
         * scoreboard never pushes the page taller than 100vh. clamp() guards
         * tiny + huge viewports. */}
        <div className="font-display tabular-nums leading-none score-shadow text-[clamp(72px,32vh,260px)]">
          {score}
        </div>
      </div>
      {!disabled && (
        <div className="absolute bottom-2 md:bottom-4 left-0 right-0 text-center font-mono text-[9px] md:text-[10px] uppercase tracking-[0.3em] opacity-50">
          Tap to score +1
        </div>
      )}
      {isWinner && (
        <div className="absolute top-2 md:top-4 left-0 right-0 text-center font-mono text-[10px] md:text-xs uppercase tracking-[0.3em] font-bold flex items-center justify-center gap-1">
          <Award className="w-3.5 h-3.5" /> Game
        </div>
      )}
    </button>
  );
}

