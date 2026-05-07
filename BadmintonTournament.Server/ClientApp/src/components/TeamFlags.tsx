import { countryCode } from '../lib/countries';
import type { Player } from '../types';
import type { WorkingTeam } from '../lib/pack';
import { Flag } from './Flag';

// Resolves player ids in a working team to their roster records, then renders
// flags. Adjacent identical flags are de-duplicated so a doubles pair from
// the same nation shows one flag (matching Node behavior).
export function TeamFlags({
  team,
  roster,
  size = 16,
}: {
  team: WorkingTeam | undefined;
  roster: Record<string, Player> | undefined;
  size?: number;
}) {
  const ids = team?.playerIds || [];
  const players = ids.map((id, i) => {
    const p = roster?.[id];
    if (p) return p;
    return { id, name: team?.players?.[i] || 'Player', country: null, photo: '', createdAt: null } as Player;
  });
  const codes = players.map((p) => countryCode(p.country)).filter(Boolean);
  if (codes.length === 0) return null;
  const out: string[] = [];
  let prev: string | null = null;
  for (const c of codes) {
    if (c !== prev) out.push(c);
    prev = c;
  }
  return (
    <span className="inline-flex items-center gap-1 shrink-0">
      {out.map((c, i) => (
        <Flag key={i} code={c} size={size} />
      ))}
    </span>
  );
}
