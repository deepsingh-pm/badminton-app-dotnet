import { describe, expect, it } from 'vitest';
import { COUNTRIES, COUNTRIES_SORTED } from '../countries';

describe('COUNTRIES_SORTED', () => {
  it('contains every entry from COUNTRIES with no additions or omissions', () => {
    expect(COUNTRIES_SORTED).toHaveLength(COUNTRIES.length);
    const sortedCodes = [...COUNTRIES_SORTED.map((c) => c.code)].sort();
    const sourceCodes = [...COUNTRIES.map((c) => c.code)].sort();
    expect(sortedCodes).toEqual(sourceCodes);
  });

  it('renders alphabetically by name (case- and diacritic-insensitive)', () => {
    // The dropdown contract: every adjacent pair must compare in
    // non-decreasing order under the same collator the sort itself uses.
    // localeCompare with sensitivity: 'base' folds case and accents so
    // "Türkiye" sorts among the T's instead of after Z.
    for (let i = 1; i < COUNTRIES_SORTED.length; i++) {
      const prev = COUNTRIES_SORTED[i - 1];
      const cur = COUNTRIES_SORTED[i];
      const cmp = prev.name.localeCompare(cur.name, undefined, { sensitivity: 'base' });
      expect(cmp).toBeLessThanOrEqual(0);
    }
  });

  it('does not mutate the source COUNTRIES array', () => {
    // The source list documents insertion order in a comment; pin that
    // the alphabetical view is a copy, not a sort-in-place.
    expect(COUNTRIES[0].code).toBe('IN');
    expect(COUNTRIES[1].code).toBe('CN');
  });
});
