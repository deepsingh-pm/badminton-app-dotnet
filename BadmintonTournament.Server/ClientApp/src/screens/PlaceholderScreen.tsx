import { ChevronLeft } from 'lucide-react';

// Generic stand-in for the screens that ship in the next prompt
// (Setup, DayMatchSetup, Tournament, Scoring, Defaults). Renders a back
// button + identifier metadata so view-machine transitions are visible
// in the browser.
export function PlaceholderScreen({
  title,
  subtitle,
  onBack,
}: {
  title: string;
  subtitle?: string;
  onBack: () => void;
}) {
  return (
    <div className="max-w-3xl mx-auto px-6 md:px-10 py-10 md:py-16">
      <button
        onClick={onBack}
        type="button"
        className="font-mono text-xs uppercase tracking-[0.25em] text-ink-muted hover:text-accent inline-flex items-center gap-1 mb-6"
      >
        <ChevronLeft className="w-4 h-4" /> Back
      </button>
      <h1 className="font-display text-4xl md:text-6xl font-black tracking-tight text-accent">{title}</h1>
      {subtitle && (
        <p className="mt-2 font-mono text-xs uppercase tracking-[0.25em] text-ink-muted">{subtitle}</p>
      )}
      <div className="mt-8 border-2 border-dashed border-ink/30 bg-surface p-8 md:p-12">
        <p className="font-body italic text-lg md:text-xl text-ink/70">
          Placeholder. Real screen lands in the next prompt.
        </p>
      </div>
    </div>
  );
}
