import { X } from 'lucide-react';
import { useState } from 'react';
import { LiveIndicator } from '../components/LiveIndicator';
import { RulesPicker } from '../components/RulesPicker';
import { saveDefaults } from '../lib/storage';
import { DEFAULT_RULES } from '../lib/scoring';
import type { LiveStatus } from '../realtime';
import type { Rules } from '../types';

// Modal-style overlay opened from the home screen header. Edits the global
// match-rules defaults that new tournaments inherit. Click-outside closes.
export function DefaultsPanel({
  initial,
  liveStatus,
  onClose,
  onSaved,
}: {
  initial: Rules | null | undefined;
  liveStatus?: LiveStatus;
  onClose: () => void;
  onSaved?: (rules: Rules) => void;
}) {
  const [rules, setRules] = useState<Rules>(initial || { ...DEFAULT_RULES });
  const [saving, setSaving] = useState(false);

  const save = async () => {
    setSaving(true);
    const result = await saveDefaults(rules);
    setSaving(false);
    if (!result) {
      alert('Could not save defaults.');
      return;
    }
    if (onSaved) onSaved(result.defaults || rules);
    onClose();
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-bg/85 p-4 md:p-8"
      onClick={onClose}
    >
      <div
        className="bg-surface border-2 border-ink max-w-2xl w-full p-5 md:p-7 slide-up"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-start justify-between mb-3">
          <div>
            <h2 className="font-display text-3xl md:text-4xl font-black leading-none">Defaults</h2>
            <p className="font-body text-sm text-ink-muted mt-2">
              Match rules used as the starting point when you create a new tournament or quick
              match. Existing tournaments keep their own saved rules.
            </p>
          </div>
          <div className="flex items-start gap-3 shrink-0">
            {liveStatus && <LiveIndicator status={liveStatus} />}
            <button
              type="button"
              onClick={onClose}
              aria-label="Close"
              className="p-1 hover:text-live"
            >
              <X className="w-5 h-5" />
            </button>
          </div>
        </div>
        <div className="mt-6">
          <RulesPicker value={rules} onChange={setRules} />
        </div>
        <div className="flex justify-end gap-3 mt-8">
          <button
            type="button"
            onClick={onClose}
            className="px-4 py-2 font-mono text-xs uppercase tracking-widest border-2 border-ink hover:bg-ink/5"
          >
            Cancel
          </button>
          <button
            type="button"
            onClick={save}
            disabled={saving}
            className="px-5 py-2 font-mono text-xs font-bold uppercase tracking-widest bg-court text-ink hover:bg-accent hover:text-bg disabled:opacity-50"
          >
            {saving ? 'Saving…' : 'Save defaults'}
          </button>
        </div>
      </div>
    </div>
  );
}
