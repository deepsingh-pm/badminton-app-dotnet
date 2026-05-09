import { ArrowRight, Download, Trash2, Trophy, Zap } from 'lucide-react';
import { useState } from 'react';
import { LiveIndicator } from '../components/LiveIndicator';
import { ShuttleIcon } from '../components/ShuttleIcon';
import { exportTournament } from '../lib/export';
import { fmtDate, statusLabel } from '../lib/scoring';
import { type IndexEntry, indexFromState, tournamentFromState } from '../lib/storage';
import type { LiveStatus } from '../realtime';
import type { MasterState } from '../types';
import { DefaultsPanel } from './DefaultsPanel';

interface Props {
  state: MasterState | null;
  liveStatus: LiveStatus;
  onNew: () => void;
  onNewDayMatch: () => void;
  onOpen: (item: IndexEntry) => void;
  onDelete: (id: string) => void;
}

export function HomeScreen({ state, liveStatus, onNew, onNewDayMatch, onOpen, onDelete }: Props) {
  const [showDefaults, setShowDefaults] = useState(false);
  const loading = state === null;
  const index: IndexEntry[] = state ? indexFromState(state).sort((a, b) => (b.updatedAt ?? 0) - (a.updatedAt ?? 0)) : [];

  const handleExport = (id: string) => {
    if (!state) return;
    const t = tournamentFromState(state, id);
    if (t) exportTournament(t);
  };

  return (
    <div className="max-w-5xl mx-auto px-6 md:px-10 py-10 md:py-16">
      <header className="border-b-2 border-ink pb-6 md:pb-8 mb-10 md:mb-14">
        <div className="flex items-center justify-between mb-2 gap-3">
          <div className="text-[10px] md:text-xs font-mono uppercase tracking-[0.25em] text-ink-muted flex items-center gap-2">
            <ShuttleIcon size={14} className="text-live" />
            {fmtDate(Date.now())} · Court Side
          </div>
          <div className="flex items-center gap-3">
            <button
              type="button"
              onClick={() => setShowDefaults(true)}
              className="text-[10px] md:text-xs font-mono uppercase tracking-[0.25em] text-ink-muted hover:text-accent"
              title="Edit default match rules used by new tournaments"
            >
              Defaults
            </button>
            <div className="text-[10px] md:text-xs font-mono uppercase tracking-[0.25em] text-ink-muted">
              Match No.{String(index.length + 1).padStart(2, '0')}
            </div>
          </div>
        </div>
        <h1 className="font-display font-black leading-[0.85] tracking-tight">
          <span className="block text-[44px] md:text-[88px] flex items-center gap-3 md:gap-5">
            Badminton
            <ShuttleIcon size={48} className="text-live hidden md:block" />
          </span>
          <span className="block text-[44px] md:text-[88px] text-accent -mt-2">Scoreboard</span>
        </h1>
        <p className="mt-4 md:mt-6 font-body text-base md:text-xl italic text-ink/70 max-w-md">
          Court-side scoring. Live brackets, group play, and BWF rally precision — for the club, the
          tournament, the casual rivalry.
        </p>

        <div className="mt-6 grid grid-cols-1 sm:grid-cols-2 gap-3">
          <button
            onClick={onNew}
            className="group bg-court text-ink hover:bg-accent hover:text-bg transition-colors px-5 py-4 md:py-5 flex items-center justify-between"
          >
            <div className="text-left">
              <div className="font-mono text-[10px] uppercase tracking-[0.3em] opacity-70">Full Format</div>
              <div className="font-display text-xl md:text-2xl font-semibold flex items-center gap-2">
                <Trophy className="w-5 h-5" /> New Tournament
              </div>
            </div>
            <ArrowRight className="w-5 h-5 -translate-x-2 group-hover:translate-x-0 opacity-0 group-hover:opacity-100 transition-all" />
          </button>
          <button
            onClick={onNewDayMatch}
            className="group bg-surface border-2 border-ink text-ink hover:bg-accent hover:text-bg transition-colors px-5 py-4 md:py-5 flex items-center justify-between"
          >
            <div className="text-left">
              <div className="font-mono text-[10px] uppercase tracking-[0.3em] opacity-70">One-off</div>
              <div className="font-display text-xl md:text-2xl font-semibold flex items-center gap-2">
                <Zap className="w-5 h-5" /> Quick Match
              </div>
            </div>
            <ArrowRight className="w-5 h-5 -translate-x-2 group-hover:translate-x-0 opacity-0 group-hover:opacity-100 transition-all" />
          </button>
        </div>
      </header>

      <section>
        <div className="flex items-center justify-between mb-5">
          <h2 className="font-mono uppercase text-xs tracking-[0.3em]">Saved</h2>
          <span className="font-mono text-xs text-ink-muted">{index.length} total</span>
        </div>
        {loading ? (
          <div className="font-mono text-sm text-ink-muted py-8">Loading…</div>
        ) : index.length === 0 ? (
          <div className="border-2 border-dashed border-ink/30 p-10 md:p-16 text-center">
            <Trophy className="w-8 h-8 mx-auto mb-4 text-ink/40" strokeWidth={1.5} />
            <p className="font-body italic text-xl mb-2">Nothing scored yet.</p>
            <p className="font-body text-sm text-ink-muted">Tap a button above to begin.</p>
          </div>
        ) : (
          <ul className="grid gap-3">
            {index.map((t, i) => {
              const isDay = t.type === 'dayMatch';
              return (
                <li key={t.id} className="slide-up" style={{ animationDelay: `${i * 40}ms` }}>
                  <div className="group border-2 border-ink bg-surface hover:bg-court hover:text-ink transition-colors flex">
                    <button
                      onClick={() => onOpen(t)}
                      className="flex-1 text-left p-4 md:p-5 flex items-center gap-3 md:gap-5 min-w-0"
                    >
                      <div className="font-mono text-xs md:text-sm w-10 md:w-12 text-ink-muted group-hover:text-accent shrink-0">
                        No.{String(i + 1).padStart(2, '0')}
                      </div>
                      <div
                        className={`shrink-0 px-2 py-1 font-mono text-[9px] uppercase tracking-widest font-bold ${
                          isDay ? 'bg-live text-ink' : 'bg-accent text-bg'
                        } group-hover:bg-accent group-hover:text-bg`}
                      >
                        {isDay ? 'Match' : 'Tourney'}
                      </div>
                      <div className="flex-1 min-w-0">
                        <div className="font-display text-lg md:text-2xl font-semibold truncate">{t.name}</div>
                        <div className="font-mono text-[10px] md:text-xs uppercase tracking-widest text-ink-muted group-hover:text-ink mt-1 flex flex-wrap gap-x-3 gap-y-1">
                          <span>{t.format}</span>
                          {!isDay && t.teamCount != null && (
                            <>
                              <span>·</span>
                              <span>
                                {t.teamCount} {t.format === 'doubles' ? 'pairs' : 'players'}
                              </span>
                            </>
                          )}
                          <span>·</span>
                          <span>{statusLabel(t.status)}</span>
                          <span>·</span>
                          {t.updatedAt && <span>{fmtDate(t.updatedAt)}</span>}
                        </div>
                      </div>
                    </button>
                    <button
                      onClick={(e) => {
                        e.stopPropagation();
                        handleExport(t.id);
                      }}
                      className="px-3 md:px-4 border-l-2 border-ink group-hover:border-ink hover:bg-accent hover:text-bg"
                      aria-label="Export JSON"
                      title="Export JSON"
                    >
                      <Download className="w-4 h-4" />
                    </button>
                    <button
                      onClick={(e) => {
                        e.stopPropagation();
                        if (confirm(`Delete "${t.name}"?`)) onDelete(t.id);
                      }}
                      className="px-3 md:px-4 border-l-2 border-ink group-hover:border-ink hover:bg-live hover:text-ink"
                      aria-label="Delete"
                    >
                      <Trash2 className="w-4 h-4" />
                    </button>
                  </div>
                </li>
              );
            })}
          </ul>
        )}
      </section>

      <footer className="mt-16 pt-6 border-t border-ink/20 font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted flex flex-wrap items-center justify-between gap-2">
        <span>BWF Rally Scoring · 21 pts · Best of 3</span>
        <LiveIndicator status={liveStatus} />
      </footer>

      {showDefaults && (
        <DefaultsPanel
          initial={state?.meta?.defaults ?? null}
          liveStatus={liveStatus}
          onClose={() => setShowDefaults(false)}
        />
      )}
    </div>
  );
}
