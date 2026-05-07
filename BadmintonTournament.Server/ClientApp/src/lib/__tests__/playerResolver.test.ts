import { describe, expect, it } from 'vitest';
import { makeResolveContext, resolvePlayer } from '../playerResolver';
import type { Player } from '../../types';

const ROSTER: Record<string, Player> = {
  // Existing roster entry — typing this name should reuse the record
  // (and pick up the saved country) on first encounter.
  p_existing: { id: 'p_existing', name: 'Alice', country: { code: 'IN', name: 'India' }, photo: '', createdAt: null },
};

describe('resolvePlayer', () => {
  it('reuses an existing roster record by name on first occurrence', () => {
    const ctx = makeResolveContext(ROSTER);
    const out = resolvePlayer(ctx, 'Alice', '', '');
    expect(out.id).toBe('p_existing');
    expect(ctx.newPlayers).toHaveLength(0);
  });

  it('mints a fresh record for a name not in the roster', () => {
    const ctx = makeResolveContext(ROSTER);
    const out = resolvePlayer(ctx, 'Carol', '', '');
    expect(out.id).toMatch(/^p_/);
    expect(out.id).not.toBe('p_existing');
    expect(ctx.newPlayers).toHaveLength(1);
    expect(ctx.newPlayers[0].id).toBe(out.id);
    expect(out.name).toBe('Carol');
  });

  it('REGRESSION: two same-named operator inputs in one setup pass produce DISTINCT ids', () => {
    // The shuttle bug — operator types "Alice" for both Side A and Side B.
    // Without the usedIds guard, both resolve calls returned the same
    // existing record from the roster, both teams ended up with the
    // identical playerIds[0], and the scoring screen lit the shuttle on
    // both sides because it (correctly) compares by id.
    const ctx = makeResolveContext(ROSTER);
    const a = resolvePlayer(ctx, 'Alice', '', '');
    const b = resolvePlayer(ctx, 'Alice', '', '');
    expect(a.id).not.toBe(b.id);
    // First call reuses the existing roster record.
    expect(a.id).toBe('p_existing');
    // Second call mints a fresh sibling — the existing record was already
    // claimed for side A inside this pass.
    expect(b.id).toMatch(/^p_/);
    expect(b.name).toBe('Alice');
    expect(ctx.newPlayers).toHaveLength(1);
    expect(ctx.newPlayers[0].id).toBe(b.id);
  });

  it('REGRESSION: two same-named operator inputs in an empty roster also produce DISTINCT ids', () => {
    // Same flow but no pre-existing roster record — the very first
    // "Alice" creates one, the second mints a separate sibling.
    const ctx = makeResolveContext({});
    const a = resolvePlayer(ctx, 'Alice', '', '');
    const b = resolvePlayer(ctx, 'Alice', '', '');
    expect(a.id).not.toBe(b.id);
    expect(ctx.newPlayers).toHaveLength(2);
  });

  it('records country/photo patches as updatedPlayers when the existing record changes', () => {
    const ctx = makeResolveContext(ROSTER);
    const out = resolvePlayer(ctx, 'Alice', 'CN', '');
    expect(out.id).toBe('p_existing');
    expect(out.country).toEqual({ code: 'CN', name: 'China' });
    expect(ctx.updatedPlayers).toHaveLength(1);
    expect(ctx.updatedPlayers[0].id).toBe('p_existing');
  });

  it('is case-insensitive on the name lookup', () => {
    const ctx = makeResolveContext(ROSTER);
    const out = resolvePlayer(ctx, 'ALICE', '', '');
    expect(out.id).toBe('p_existing');
  });

  it('preserves the operator-typed casing on the returned record name', () => {
    // The first resolve doesn't change Alice's stored name (it reuses
    // the roster record verbatim). A *fresh* mint takes the typed name
    // exactly as entered.
    const ctx = makeResolveContext({});
    const out = resolvePlayer(ctx, 'aLiCe', '', '');
    expect(out.name).toBe('aLiCe');
  });

  it('all four players in a same-name doubles match resolve to four distinct ids', () => {
    // Operator inputs for a doubles dayMatch with two players named
    // "Alice" and two players named "Bob" (one of each on each side).
    const ctx = makeResolveContext(ROSTER);
    const aliceA = resolvePlayer(ctx, 'Alice', '', '');
    const bobA = resolvePlayer(ctx, 'Bob', '', '');
    const aliceB = resolvePlayer(ctx, 'Alice', '', '');
    const bobB = resolvePlayer(ctx, 'Bob', '', '');
    const ids = [aliceA.id, bobA.id, aliceB.id, bobB.id];
    expect(new Set(ids).size).toBe(4);
  });
});
