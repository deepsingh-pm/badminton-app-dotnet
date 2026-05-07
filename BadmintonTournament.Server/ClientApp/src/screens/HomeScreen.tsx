import { ArrowRight, Trophy, Zap } from 'lucide-react';
import { LiveIndicator } from '../components/LiveIndicator';
import type { LiveStatus } from '../realtime';

interface Props {
  liveStatus: LiveStatus;
  onNew: () => void;
  onNewDayMatch: () => void;
  onOpenDefaults: () => void;
  // Foundation prompt only — these "open existing" affordances are stubbed
  // until the real list of saved tournaments lands in the next prompt.
  onOpenTournamentDemo: () => void;
  onOpenScoreDemo: () => void;
}

// Placeholder home screen. Real implementation (saved-list, defaults panel
// modal, etc.) lands in the screens prompt — for now this shell exercises
// the view machine's transitions and renders the live indicator.
export function HomeScreen({ liveStatus, onNew, onNewDayMatch, onOpenDefaults, onOpenTournamentDemo, onOpenScoreDemo }: Props) {
  return (
    <div className="max-w-5xl mx-auto px-6 md:px-10 py-10 md:py-16">
      <header className="border-b-2 border-ink pb-6 md:pb-8 mb-10 md:mb-14">
        <div className="font-mono text-[10px] md:text-xs uppercase tracking-[0.25em] text-ink-muted mb-2">
          Court Side · Foundation scaffold
        </div>
        <h1 className="font-display font-black leading-[0.85] tracking-tight">
          <span className="block text-[44px] md:text-[88px]">Badminton</span>
          <span className="block text-[44px] md:text-[88px] text-accent -mt-2">Scoreboard</span>
        </h1>
        <p className="mt-4 md:mt-6 font-body text-base md:text-xl italic text-ink/70 max-w-md">
          Court-side scoring. Live brackets, group play, and BWF rally precision.
        </p>

        <div className="mt-6 grid grid-cols-1 sm:grid-cols-2 gap-3">
          <NavButton
            kind="primary"
            label="New Tournament"
            kicker="Full Format"
            icon={<Trophy className="w-5 h-5" />}
            onClick={onNew}
          />
          <NavButton
            kind="secondary"
            label="Quick Match"
            kicker="One-off"
            icon={<Zap className="w-5 h-5" />}
            onClick={onNewDayMatch}
          />
        </div>
      </header>

      <section className="space-y-3">
        <h2 className="font-mono uppercase text-xs tracking-[0.3em] text-ink-muted">View-machine smoke test</h2>
        <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-3 gap-2">
          <DemoButton onClick={onOpenTournamentDemo}>Open tournament demo</DemoButton>
          <DemoButton onClick={onOpenScoreDemo}>Open scoring demo</DemoButton>
          <DemoButton onClick={onOpenDefaults}>Open defaults</DemoButton>
        </div>
      </section>

      <footer className="mt-16 pt-6 border-t border-ink/20 font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted flex flex-wrap items-center justify-between gap-2">
        <span>BWF Rally Scoring · 21 pts · Best of 3</span>
        <LiveIndicator status={liveStatus} />
      </footer>
    </div>
  );
}

function NavButton({ kind, label, kicker, icon, onClick }: {
  kind: 'primary' | 'secondary';
  label: string;
  kicker: string;
  icon: React.ReactNode;
  onClick: () => void;
}) {
  const base = 'group transition-colors px-5 py-4 md:py-5 flex items-center justify-between';
  const palette = kind === 'primary'
    ? 'bg-court text-ink hover:bg-accent hover:text-bg'
    : 'bg-surface border-2 border-ink text-ink hover:bg-accent hover:text-bg';
  return (
    <button onClick={onClick} className={`${base} ${palette}`} type="button">
      <div className="text-left">
        <div className="font-mono text-[10px] uppercase tracking-[0.3em] opacity-70">{kicker}</div>
        <div className="font-display text-xl md:text-2xl font-semibold flex items-center gap-2">
          {icon} {label}
        </div>
      </div>
      <ArrowRight className="w-5 h-5 -translate-x-2 group-hover:translate-x-0 opacity-0 group-hover:opacity-100 transition-all" />
    </button>
  );
}

function DemoButton({ onClick, children }: { onClick: () => void; children: React.ReactNode }) {
  return (
    <button
      onClick={onClick}
      type="button"
      className="font-mono text-xs uppercase tracking-widest border border-border bg-surface text-ink-muted hover:text-accent hover:border-accent px-3 py-2 transition-colors"
    >
      {children}
    </button>
  );
}
