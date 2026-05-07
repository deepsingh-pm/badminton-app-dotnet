import type { Rules } from '../types';
import { DEFAULT_RULES } from '../lib/scoring';
import { Field } from './Field';

// Per-tournament match rules: points to win, win-by-2 cap, best-of.
// `value` is { pointsToWin, pointsCap, gamesToWin } (gtw 1=BO1, 2=BO3, 3=BO5).
// Cap == ptw is the "no cap / no overtime" form (game ends at ptw exactly).
// `disabled` renders a read-only summary — used when a match has scored
// points so the rules can't shift mid-game.

const POINTS_PRESETS = [21, 15, 11];
const CAP_PRESETS = [30, 21, 15];
const BEST_OF_OPTS: { gtw: number; label: string }[] = [
  { gtw: 1, label: '1 Game' },
  { gtw: 2, label: 'Best of 3' },
  { gtw: 3, label: 'Best of 5' },
];

export function bestOfLabel(gtw: number): string {
  return BEST_OF_OPTS.find((o) => o.gtw === gtw)?.label || `Best of ${gtw * 2 - 1}`;
}

export function RulesPicker({
  value,
  onChange,
  disabled = false,
}: {
  value: Rules | null | undefined;
  onChange: (rules: Rules) => void;
  disabled?: boolean;
}) {
  const ptw = value?.pointsToWin ?? DEFAULT_RULES.pointsToWin;
  const cap = value?.pointsCap ?? DEFAULT_RULES.pointsCap;
  const gtw = value?.gamesToWin ?? DEFAULT_RULES.gamesToWin;

  const setPtw = (n: number | string) => {
    const ptwNew = Math.max(1, Math.min(99, Math.round(Number(n) || 0)));
    onChange({ pointsToWin: ptwNew, pointsCap: Math.max(cap, ptwNew), gamesToWin: gtw });
  };
  const setCap = (n: number | string) => {
    const capNew = Math.max(ptw, Math.min(999, Math.round(Number(n) || 0)));
    onChange({ pointsToWin: ptw, pointsCap: capNew, gamesToWin: gtw });
  };
  const setGtw = (n: number) => onChange({ pointsToWin: ptw, pointsCap: cap, gamesToWin: n });

  if (disabled) {
    return (
      <Field label="Match Rules">
        <div className="font-mono text-sm text-ink-muted flex items-center gap-3 flex-wrap">
          <span>{ptw} pts</span>
          <span>·</span>
          <span>{cap === ptw ? 'no cap' : `cap ${cap}`}</span>
          <span>·</span>
          <span>{bestOfLabel(gtw)}</span>
          <span className="text-[10px] uppercase tracking-widest text-ink-muted/70">(locked — match in progress)</span>
        </div>
      </Field>
    );
  }

  // Shared custom-number-input style. bg-surface-2 gives the field its own
  // surface against the page bg so the digits read cleanly; explicit text
  // color guards against Chromium form-control inheritance bugs that were
  // rendering the entered number invisible. Lime border on focus matches
  // the active-selection color used by the preset buttons.
  const customInputClass =
    'w-20 min-w-[72px] border-2 border-ink py-2 px-2 font-mono text-base text-center bg-surface-2 text-ink placeholder:text-ink/30 focus:outline-none focus:border-accent';
  const labelClass = 'font-mono text-[10px] uppercase tracking-widest text-ink-muted mb-2';

  const presetBtn = (n: number, current: number, onClick: () => void) => (
    <button
      type="button"
      key={n}
      onClick={onClick}
      className={`flex-1 border-2 border-ink py-2 font-mono text-base font-bold transition-colors ${
        current === n ? 'bg-accent text-bg' : 'hover:bg-ink/5'
      }`}
    >
      {n}
    </button>
  );

  return (
    <Field label="Match Rules" hint="Points · cap · best-of">
      <div className="space-y-4">
        {/* Points to win */}
        <div>
          <div className={labelClass}>Points to win</div>
          <div className="flex gap-1">
            {POINTS_PRESETS.map((n) => presetBtn(n, ptw, () => setPtw(n)))}
            <input
              type="number"
              min="1"
              max="99"
              value={POINTS_PRESETS.includes(ptw) ? '' : ptw}
              onChange={(e) => setPtw(e.target.value)}
              placeholder="…"
              aria-label="Custom points to win"
              className={customInputClass}
            />
          </div>
        </div>

        {/* Cap */}
        <div>
          <div className={labelClass}>Win-by-2 cap</div>
          <div className="flex gap-1">
            {CAP_PRESETS.filter((n) => n >= ptw).map((n) => presetBtn(n, cap, () => setCap(n)))}
            <button
              type="button"
              onClick={() => setCap(ptw)}
              title="Game ends at points-to-win exactly — no overtime."
              className={`px-3 border-2 border-ink py-2 font-mono text-[10px] uppercase tracking-widest font-bold transition-colors ${
                cap === ptw ? 'bg-accent text-bg' : 'hover:bg-ink/5'
              }`}
            >
              No cap
            </button>
            <input
              type="number"
              min={ptw}
              max="999"
              value={CAP_PRESETS.includes(cap) || cap === ptw ? '' : cap}
              onChange={(e) => setCap(e.target.value)}
              placeholder="…"
              aria-label="Custom cap"
              className={customInputClass}
            />
          </div>
        </div>

        {/* Best of — fixed 1/3/5 toggle, no custom (real badminton doesn't
            use other values; even numbers would allow ties). */}
        <div>
          <div className={labelClass}>Best of</div>
          <div className="flex gap-1">
            {BEST_OF_OPTS.map((opt) => (
              <button
                key={opt.gtw}
                type="button"
                onClick={() => setGtw(opt.gtw)}
                className={`flex-1 border-2 border-ink py-2 font-mono text-xs uppercase tracking-widest font-bold transition-colors ${
                  gtw === opt.gtw ? 'bg-accent text-bg' : 'hover:bg-ink/5'
                }`}
              >
                {opt.label}
              </button>
            ))}
          </div>
        </div>
      </div>
    </Field>
  );
}
