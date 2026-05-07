import type { ReactNode } from 'react';

// Setup-form field wrapper: small uppercase label + italic hint above the
// child control. Mirrors the Node Field() helper.
export function Field({
  label,
  hint,
  children,
}: {
  label: string;
  hint?: string;
  children: ReactNode;
}) {
  return (
    <div>
      <div className="flex items-baseline justify-between mb-3">
        <div className="font-mono text-[10px] md:text-xs uppercase tracking-[0.3em] font-bold">{label}</div>
        {hint && <div className="font-body italic text-xs md:text-sm text-ink-muted">{hint}</div>}
      </div>
      {children}
    </div>
  );
}
