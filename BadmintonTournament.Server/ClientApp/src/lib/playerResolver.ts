// Resolve operator-typed player names to roster Player records when
// creating a tournament or quick match. Two same-named players inside the
// same setup pass MUST resolve to distinct records — otherwise the
// shuttle indicator on the scoring screen attaches to a single playerId
// that's shared by both teams, and lights up on both sides at once.
//
// `usedIds` is the seen-this-pass set: if a name lookup would return a
// player whose id has already been claimed by an earlier resolve call,
// fall through to the create branch instead. Across separate setup
// passes (e.g. a new tournament started later) the same name still
// auto-fills from roster as expected.

import { countryCode, expandCountryClient } from './countries';
import { uid } from './uid';
import type { Player } from '../types';

export interface ResolveContext {
  // Built once per setup pass from the current roster snapshot.
  byName: Map<string, Player>;
  // Mutated as resolve() runs — every player id assigned during this
  // setup pass is added so subsequent same-name lookups branch to a
  // fresh record.
  usedIds: Set<string>;
  // Filled with brand-new Player records to ship via PUT
  // /api/tournament's newPlayers field.
  newPlayers: Player[];
  // Filled with mutated existing records (country / photo updates) so
  // callers can savePlayer() each one after the tournament write.
  updatedPlayers: Player[];
}

export function makeResolveContext(roster: Record<string, Player>): ResolveContext {
  const byName = new Map<string, Player>();
  Object.values(roster || {}).forEach((p) => byName.set(p.name.toLowerCase(), p));
  return {
    byName,
    usedIds: new Set<string>(),
    newPlayers: [],
    updatedPlayers: [],
  };
}

export function resolvePlayer(
  ctx: ResolveContext,
  rawName: string,
  country: string,
  photo: string,
): Player {
  const trimmed = rawName.trim();
  const existing = ctx.byName.get(trimmed.toLowerCase());

  // Reuse the existing roster record only when it hasn't already been
  // claimed by an earlier resolve in this pass. The id-collision guard
  // is what keeps two same-named operator inputs from collapsing into a
  // single shared playerId on opposite sides of the same match.
  if (existing && !ctx.usedIds.has(existing.id)) {
    const patch: Partial<Player> = {};
    if (country && country !== countryCode(existing.country)) patch.country = expandCountryClient(country);
    if (photo && photo !== existing.photo) patch.photo = photo;
    if (Object.keys(patch).length) {
      const merged: Player = { ...existing, ...patch };
      ctx.updatedPlayers.push(merged);
      ctx.byName.set(trimmed.toLowerCase(), merged);
      ctx.usedIds.add(merged.id);
      return merged;
    }
    ctx.usedIds.add(existing.id);
    return existing;
  }

  // Two cases land here: name doesn't exist in roster yet, OR name
  // exists but its record was already used by an earlier resolve in
  // this pass. Either way we mint a fresh player.
  const id = `p_${uid()}`;
  const created: Player = {
    id,
    name: trimmed,
    country: expandCountryClient(country),
    photo: photo || '',
    createdAt: new Date().toISOString(),
  };
  ctx.newPlayers.push(created);
  // Don't update byName — the existing same-name record is still valid
  // for future passes; this fresh record is intentionally a sibling.
  ctx.usedIds.add(id);
  return created;
}
