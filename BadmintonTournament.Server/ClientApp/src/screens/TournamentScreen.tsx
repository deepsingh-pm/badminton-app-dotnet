import { Activity, ChevronLeft, Crown, Download, Layers, Trophy } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { LiveIndicator } from '../components/LiveIndicator';
import { MatchRow } from '../components/MatchRow';
import { TeamFlags } from '../components/TeamFlags';
import { exportTournament } from '../lib/export';
import type { WorkingGroup, WorkingMatch, WorkingTeam, WorkingTournament } from '../lib/pack';
import type { LiveStatus } from '../realtime';
import {
  allGroupsComplete,
  buildKnockoutSeeds,
  computeMatchState,
  computeStandings,
  ROUND_LABELS,
  statusLabel,
} from '../lib/scoring';
import { saveTournament, tournamentFromState } from '../lib/storage';
import { groupLetter, uid } from '../lib/uid';
import type { MasterState } from '../types';

type Tab = 'groups' | 'bracket' | 'matches';

interface Props {
  id: string;
  state: MasterState | null;
  liveStatus: LiveStatus;
  onBack: () => void;
  onScore: (matchId: string) => void;
}

export function TournamentScreen({ id, state, liveStatus, onBack, onScore }: Props) {
  // Local copy so the auto-progress effects (group→knockout, knockout
  // advance) can mutate without waiting for the SignalR refetch round-trip.
  const [tournament, setTournament] = useState<WorkingTournament | null>(null);
  const [tab, setTab] = useState<Tab>('groups');

  // Re-derive whenever the master state changes — but skip if the incoming
  // state is *older* than what we have locally (e.g. our own save hasn't
  // round-tripped through SignalR yet). Mirrors Node's "fresher local wins"
  // guard.
  useEffect(() => {
    if (!state) return;
    const t = tournamentFromState(state, id);
    if (!t) return;
    setTournament((prev) => {
      if (prev && prev.updatedAt && t.updatedAt && t.updatedAt < prev.updatedAt) return prev;
      return t;
    });
    if (t.status === 'complete') setTab('bracket');
  }, [state, id]);

  // After group stage completes, auto-build knockout. Once knockout is
  // running, fill the next round whenever the current one finishes.
  useEffect(() => {
    if (!tournament) return;
    const t = tournament;
    if (t.status === 'group' && t.formatConfig && allGroupsComplete(t.groups, t.matches, t.rules)) {
      generateKnockout(t);
    } else if (t.status === 'knockout') {
      progressKnockout(t);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [tournament]);

  const generateKnockout = async (t: WorkingTournament) => {
    if (!t.formatConfig) return;
    const seeds = buildKnockoutSeeds(t.groups, t.teams, t.matches, t.formatConfig, t.rules);
    const firstRound = t.bracket.rounds[0];
    if (!firstRound) return;
    const matchesByRound: Record<string, string[]> = {};
    const newMatches = { ...t.matches };
    matchesByRound[firstRound] = seeds.map((p, i) => {
      const mid = uid();
      newMatches[mid] = {
        id: mid,
        teamA: p.teamA,
        teamB: p.teamB,
        games: [{ scoreA: 0, scoreB: 0, servers: [], scorers: [] }],
        stage: 'knockout',
        round: firstRound,
        slot: i,
        servingPlayerId: null,
      };
      return mid;
    });
    const updated: WorkingTournament = {
      ...t,
      matches: newMatches,
      bracket: { ...t.bracket, matchesByRound },
      status: 'knockout',
      updatedAt: Date.now(),
    };
    await saveTournament(updated);
    setTournament(updated);
  };

  const progressKnockout = async (t: WorkingTournament) => {
    const rounds = t.bracket.rounds;
    const updated: WorkingTournament = {
      ...t,
      matches: { ...t.matches },
      bracket: { ...t.bracket, matchesByRound: { ...t.bracket.matchesByRound } },
    };
    let dirty = false;

    for (let r = 0; r < rounds.length - 1; r++) {
      const cur = rounds[r];
      const next = rounds[r + 1];
      const curMatchIds = updated.bracket.matchesByRound[cur] || [];
      const nextMatchIds = updated.bracket.matchesByRound[next] || [];

      const allDone = curMatchIds.every((mid) =>
        computeMatchState(updated.matches[mid].games, updated.rules).complete,
      );
      if (!allDone) break;

      if (nextMatchIds.length === 0) {
        const nextRoundMatches: string[] = [];
        for (let i = 0; i < curMatchIds.length; i += 2) {
          const m1 = updated.matches[curMatchIds[i]];
          const m2 = updated.matches[curMatchIds[i + 1]];
          const w1Id = computeMatchState(m1.games, updated.rules).winner === 'A' ? m1.teamA : m1.teamB;
          const w2Id = computeMatchState(m2.games, updated.rules).winner === 'A' ? m2.teamA : m2.teamB;
          const id2 = uid();
          updated.matches[id2] = {
            id: id2,
            teamA: w1Id,
            teamB: w2Id,
            games: [{ scoreA: 0, scoreB: 0, servers: [], scorers: [] }],
            stage: 'knockout',
            round: next,
            slot: i / 2,
            servingPlayerId: null,
          };
          nextRoundMatches.push(id2);
        }
        updated.bracket.matchesByRound[next] = nextRoundMatches;
        dirty = true;
      }
    }

    // Crown the champion when the final completes.
    const finalRound = rounds[rounds.length - 1];
    const finalMatches = updated.bracket.matchesByRound[finalRound] || [];
    if (finalMatches.length === 1) {
      const fm = updated.matches[finalMatches[0]];
      const ms = computeMatchState(fm.games, updated.rules);
      if (ms.complete && updated.status !== 'complete') {
        updated.status = 'complete';
        updated.championId = ms.winner === 'A' ? fm.teamA : fm.teamB;
        dirty = true;
      }
    }

    if (dirty) {
      updated.updatedAt = Date.now();
      await saveTournament(updated);
      setTournament(updated);
    }
  };

  if (!tournament) {
    return <div className="max-w-5xl mx-auto px-6 py-16 font-mono text-sm text-ink-muted">Loading…</div>;
  }

  const t = tournament;
  const champion = t.championId ? t.teams.find((x) => x.id === t.championId) : null;

  return (
    <div className="max-w-6xl mx-auto px-5 md:px-10 py-8 md:py-10">
      <div className="flex items-center justify-between gap-3 mb-6">
        <button
          onClick={onBack}
          className="flex items-center gap-1.5 font-mono text-xs uppercase tracking-widest hover:text-live"
        >
          <ChevronLeft className="w-4 h-4" /> Back to Home
        </button>
        <LiveIndicator status={liveStatus} />
      </div>

      <header className="border-b-2 border-ink pb-6 mb-6">
        <div className="flex items-start justify-between gap-3 mb-2">
          <div className="flex items-center gap-3 flex-wrap">
            <span
              className={`font-mono text-[10px] uppercase tracking-[0.25em] px-2 py-1 ${
                t.status === 'complete' ? 'bg-accent text-bg' : 'bg-court text-ink'
              }`}
            >
              {statusLabel(t.status)}
            </span>
            <span className="font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted">
              {t.format} · {t.teamCount} {t.format === 'doubles' ? 'pairs' : 'players'}
            </span>
          </div>
          <button
            onClick={() => exportTournament(t)}
            className="shrink-0 inline-flex items-center gap-1.5 border-2 border-ink hover:bg-court hover:text-ink px-3 py-1.5 font-mono text-[10px] uppercase tracking-widest font-bold"
            title="Download tournament JSON"
          >
            <Download className="w-3.5 h-3.5" /> JSON
          </button>
        </div>
        <h1 className="font-display text-4xl md:text-6xl font-black leading-[0.9]">{t.name}</h1>
        {champion && (
          <div className="mt-4 inline-flex items-center gap-2 bg-accent text-bg px-3 py-2">
            <Crown className="w-4 h-4" />
            <span className="font-mono text-xs uppercase tracking-widest font-bold">Champion</span>
            <span className="font-body italic text-lg ml-1">{champion.label}</span>
          </div>
        )}
      </header>

      <nav className="flex border-2 border-ink mb-6 md:mb-8">
        {(
          [
            { id: 'groups', label: 'Groups', icon: Layers },
            { id: 'bracket', label: 'Bracket', icon: Trophy },
            { id: 'matches', label: 'All Matches', icon: Activity },
          ] as const
        ).map((item, i, arr) => (
          <button
            key={item.id}
            onClick={() => setTab(item.id)}
            className={`flex-1 px-3 py-3 md:py-4 font-mono text-[10px] md:text-xs uppercase tracking-[0.25em] font-bold flex items-center justify-center gap-1.5 md:gap-2 transition-colors ${
              tab === item.id ? 'bg-court text-ink' : 'hover:bg-ink/5'
            } ${i < arr.length - 1 ? 'border-r-2 border-ink' : ''}`}
          >
            <item.icon className="w-3.5 h-3.5 md:w-4 md:h-4" />
            <span className="hidden sm:inline">{item.label}</span>
          </button>
        ))}
      </nav>

      {tab === 'groups' && <GroupsView t={t} onScore={onScore} />}
      {tab === 'bracket' && <BracketView t={t} onScore={onScore} />}
      {tab === 'matches' && <MatchesView t={t} onScore={onScore} />}
    </div>
  );
}

function GroupsView({ t, onScore }: { t: WorkingTournament; onScore: (matchId: string) => void }) {
  return (
    <div className="grid gap-6 md:gap-8 md:grid-cols-2">
      {t.groups.map((g, gi) => (
        <GroupCard key={g.id} group={g} groupIdx={gi} t={t} onScore={onScore} />
      ))}
    </div>
  );
}

function GroupCard({
  group,
  groupIdx,
  t,
  onScore,
}: {
  group: WorkingGroup;
  groupIdx: number;
  t: WorkingTournament;
  onScore: (matchId: string) => void;
}) {
  const standings = useMemo(() => computeStandings(group, t.teams, t.matches, t.rules), [group, t]);
  const advCount = t.formatConfig?.advance ?? 0;

  return (
    <div className="border-2 border-ink bg-surface">
      <div className="border-b-2 border-ink px-4 py-3 flex items-center justify-between bg-court text-ink">
        <div className="flex items-center gap-3">
          <span className="font-display font-black text-2xl">{groupLetter(groupIdx)}</span>
          <span className="font-mono text-[10px] uppercase tracking-[0.25em] opacity-70">Group · Round Robin</span>
        </div>
        <span className="font-mono text-[10px] uppercase tracking-widest opacity-70">Top {advCount} advance</span>
      </div>

      <div className="px-4 py-4">
        <table className="w-full text-sm">
          <thead>
            <tr className="font-mono text-[10px] uppercase tracking-widest text-ink-muted">
              <th className="text-left pb-2 w-6">#</th>
              <th className="text-left pb-2">Team</th>
              <th className="text-center pb-2 w-7">P</th>
              <th className="text-center pb-2 w-7">W</th>
              <th className="text-center pb-2 w-9">GD</th>
              <th className="text-center pb-2 w-10">PD</th>
            </tr>
          </thead>
          <tbody>
            {standings.map((row, idx) => {
              const advances = idx < advCount;
              const gd = row.gamesFor - row.gamesAgainst;
              const pd = row.pointsFor - row.pointsAgainst;
              return (
                <tr key={row.teamId} className="border-t border-ink/15">
                  <td className="py-2 font-mono text-xs">
                    <span
                      className={`inline-flex items-center justify-center w-5 h-5 ${
                        advances ? 'bg-accent text-bg font-bold' : 'text-ink-muted'
                      }`}
                    >
                      {idx + 1}
                    </span>
                  </td>
                  <td className="py-2 font-display truncate max-w-[140px] md:max-w-[200px]">{row.team?.label}</td>
                  <td className="py-2 text-center font-mono text-xs">{row.played}</td>
                  <td className="py-2 text-center font-mono text-xs font-bold">{row.won}</td>
                  <td className="py-2 text-center font-mono text-xs">{gd > 0 ? `+${gd}` : gd}</td>
                  <td className="py-2 text-center font-mono text-xs">{pd > 0 ? `+${pd}` : pd}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>

      <div className="border-t-2 border-ink px-4 py-3 bg-bg">
        <div className="font-mono text-[10px] uppercase tracking-[0.25em] mb-2 font-bold">Matches</div>
        <ul className="space-y-1.5">
          {group.matchIds.map((mid) => {
            const m = t.matches[mid];
            return <MatchRow key={mid} match={m} t={t} onScore={onScore} />;
          })}
        </ul>
      </div>
    </div>
  );
}

function BracketView({ t, onScore }: { t: WorkingTournament; onScore: (matchId: string) => void }) {
  if (t.status === 'group') {
    return (
      <div className="border-2 border-dashed border-ink/30 p-10 md:p-16 text-center">
        <Layers className="w-8 h-8 mx-auto mb-4 text-ink/40" strokeWidth={1.5} />
        <p className="font-body italic text-xl mb-2">Bracket locked.</p>
        <p className="font-body text-sm text-ink-muted">
          Complete all group matches to unlock the knockout stage.
        </p>
      </div>
    );
  }

  const rounds = t.bracket.rounds;

  return (
    <div className="overflow-x-auto -mx-5 md:-mx-10 px-5 md:px-10">
      <div className="flex gap-4 md:gap-8 min-w-max pb-4">
        {rounds.map((r, ri) => {
          const matchIds = t.bracket.matchesByRound[r] || [];
          return (
            <div key={r} className="flex flex-col" style={{ minWidth: 240 }}>
              <div className="font-mono text-[10px] uppercase tracking-[0.25em] font-bold mb-3 pb-2 border-b-2 border-ink">
                {ROUND_LABELS[r]}
              </div>
              <div
                className="flex-1 flex flex-col justify-around gap-3"
                style={{ gap: ri === 0 ? '12px' : `${12 + ri * 40}px` }}
              >
                {matchIds.length > 0
                  ? matchIds.map((mid) => {
                      const m = t.matches[mid];
                      return (
                        <BracketMatch
                          key={mid}
                          match={m}
                          t={t}
                          onScore={onScore}
                          isFinal={r === rounds[rounds.length - 1]}
                        />
                      );
                    })
                  : Array.from({ length: bracketSlotsForRound(t, r) }).map((_, i) => (
                      <div key={i} className="border-2 border-dashed border-ink/25 p-3 bg-transparent">
                        <div className="font-mono text-[9px] uppercase tracking-widest text-ink-muted/60">TBD</div>
                        <div className="font-display text-sm text-ink-muted/60">Awaiting winners</div>
                      </div>
                    ))}
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
}

function bracketSlotsForRound(t: WorkingTournament, round: string): number {
  const rounds = t.bracket.rounds;
  const idx = rounds.indexOf(round as 'QF' | 'SF' | 'F');
  if (idx === -1) return 0;
  const firstRoundMatches =
    (t.bracket.matchesByRound[rounds[0]] || []).length ||
    ((t.formatConfig?.groups ?? 0) * (t.formatConfig?.advance ?? 0)) / 2;
  return Math.max(1, Math.floor(firstRoundMatches / Math.pow(2, idx)));
}

function BracketMatch({
  match,
  t,
  onScore,
  isFinal,
}: {
  match: WorkingMatch;
  t: WorkingTournament;
  onScore: (matchId: string) => void;
  isFinal: boolean;
}) {
  const a = t.teams.find((x) => x.id === match.teamA);
  const b = t.teams.find((x) => x.id === match.teamB);
  const ms = computeMatchState(match.games, t.rules);
  const inProgress = match.games.some((g) => g.scoreA + g.scoreB > 0) && !ms.complete;

  return (
    <button
      onClick={() => onScore(match.id)}
      className={`text-left border-2 border-ink transition-all hover:bg-court hover:text-ink group ${
        isFinal && ms.complete ? 'bg-accent text-bg' : 'bg-surface text-ink'
      }`}
    >
      <SidePill
        team={a}
        roster={t.roster}
        score={match.games.map((g) => g.scoreA)}
        winner={ms.winner === 'A'}
        dimmed={ms.complete && ms.winner === 'B'}
      />
      <div className="border-t border-ink group-hover:border-ink" />
      <SidePill
        team={b}
        roster={t.roster}
        score={match.games.map((g) => g.scoreB)}
        winner={ms.winner === 'B'}
        dimmed={ms.complete && ms.winner === 'A'}
      />
      <div className="border-t border-ink group-hover:border-ink px-3 py-1 font-mono text-[9px] uppercase tracking-widest flex items-center justify-between">
        <span className="text-ink-muted group-hover:text-accent">
          {ms.complete ? 'Complete' : inProgress ? 'Live' : 'Tap to score'}
        </span>
        {isFinal && ms.complete && <Crown className="w-3 h-3" />}
      </div>
    </button>
  );
}

function SidePill({
  team,
  roster,
  score,
  winner,
  dimmed,
}: {
  team: WorkingTeam | undefined;
  roster: WorkingTournament['roster'];
  score: number[];
  winner: boolean;
  dimmed: boolean;
}) {
  return (
    <div className={`flex items-center justify-between px-3 py-2 ${winner ? 'font-bold' : ''} ${dimmed ? 'opacity-50' : ''}`}>
      <span className="flex items-center gap-2 min-w-0">
        <TeamFlags team={team} roster={roster} size={14} />
        <span className="font-display text-sm md:text-base truncate">{team?.label || 'TBD'}</span>
      </span>
      <span className="font-mono text-xs tabular-nums ml-3 shrink-0">
        {score.map((s, i) => (
          <span key={i} className="ml-1">
            {s}
          </span>
        ))}
      </span>
    </div>
  );
}

function MatchesView({ t, onScore }: { t: WorkingTournament; onScore: (matchId: string) => void }) {
  const grouped: { label: string; matches: WorkingMatch[] }[] = [];
  t.groups.forEach((g, gi) => {
    grouped.push({ label: `Group ${groupLetter(gi)}`, matches: g.matchIds.map((id) => t.matches[id]) });
  });
  t.bracket.rounds.forEach((r) => {
    const ids = t.bracket.matchesByRound[r] || [];
    if (ids.length) grouped.push({ label: ROUND_LABELS[r], matches: ids.map((id) => t.matches[id]) });
  });

  return (
    <div className="space-y-6">
      {grouped.map((g, gi) => (
        <div key={gi}>
          <div className="font-mono text-[10px] uppercase tracking-[0.25em] font-bold mb-2 pb-1 border-b border-ink">
            {g.label}
          </div>
          <ul className="divide-y divide-ink/15">
            {g.matches.map((m) => (
              <MatchRow key={m.id} match={m} t={t} onScore={onScore} />
            ))}
          </ul>
        </div>
      ))}
    </div>
  );
}
