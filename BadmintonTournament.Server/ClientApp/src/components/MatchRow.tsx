import { Check, Play } from 'lucide-react';
import { computeMatchState, gameWinner } from '../lib/scoring';
import type { WorkingMatch, WorkingTournament } from '../lib/pack';
import { TeamFlags } from './TeamFlags';

// One match row used in both the GroupCard "Matches" list and the All
// Matches tab. Shows team labels + flags, per-game scores (orange when live),
// and a tail icon: check when complete, "Live" badge when in progress, play
// arrow when scheduled.
export function MatchRow({
  match,
  t,
  onScore,
  showRound = false,
}: {
  match: WorkingMatch;
  t: WorkingTournament;
  onScore: (matchId: string) => void;
  showRound?: boolean;
}) {
  const teamA = t.teams.find((x) => x.id === match.teamA);
  const teamB = t.teams.find((x) => x.id === match.teamB);
  const ms = computeMatchState(match.games, t.rules);
  const inProgress = match.games.some((g) => g.scoreA + g.scoreB > 0) && !ms.complete;

  return (
    <li>
      <button
        onClick={() => onScore(match.id)}
        className="w-full text-left flex items-center gap-2 md:gap-3 px-2 py-2 transition-colors hover:bg-court hover:text-ink group"
      >
        {showRound && (
          <span className="font-mono text-[9px] uppercase tracking-widest text-ink-muted group-hover:text-accent w-8">
            {match.round}
          </span>
        )}
        <div className="flex-1 min-w-0">
          <div className="grid grid-cols-[1fr_auto_1fr] items-center gap-2 md:gap-3">
            <div
              className={`flex items-center justify-end gap-2 min-w-0 ${
                ms.winner === 'A' ? 'font-bold' : ms.complete ? 'opacity-50' : ''
              }`}
            >
              <TeamFlags team={teamA} roster={t.roster} size={14} />
              <span className="font-display text-sm md:text-base truncate">{teamA?.label || '—'}</span>
            </div>
            <div className="font-mono text-xs md:text-sm tabular-nums whitespace-nowrap px-1">
              {match.games.map((g, i) => {
                const w = gameWinner(g.scoreA, g.scoreB, t.rules);
                const live = !w && g.scoreA + g.scoreB > 0;
                return (
                  <span key={i} className={`mx-0.5 ${live ? 'text-live font-bold' : ''}`}>
                    {g.scoreA}–{g.scoreB}
                    {i < match.games.length - 1 ? ',' : ''}
                  </span>
                );
              })}
              {match.games.length === 1 && match.games[0].scoreA === 0 && match.games[0].scoreB === 0 && (
                <span className="text-ink-muted group-hover:text-accent">vs</span>
              )}
            </div>
            <div
              className={`flex items-center justify-start gap-2 min-w-0 ${
                ms.winner === 'B' ? 'font-bold' : ms.complete ? 'opacity-50' : ''
              }`}
            >
              <span className="font-display text-sm md:text-base truncate">{teamB?.label || '—'}</span>
              <TeamFlags team={teamB} roster={t.roster} size={14} />
            </div>
          </div>
        </div>
        <div className="shrink-0 w-12 text-right">
          {ms.complete ? (
            <Check className="w-4 h-4 inline text-ink group-hover:text-accent" />
          ) : inProgress ? (
            <span className="font-mono text-[9px] uppercase tracking-widest text-live group-hover:text-accent">Live</span>
          ) : (
            <Play className="w-3.5 h-3.5 inline opacity-50 group-hover:opacity-100" />
          )}
        </div>
      </button>
    </li>
  );
}
