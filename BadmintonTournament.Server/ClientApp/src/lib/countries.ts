// Trimmed list focused on badminton-active nations + common generals.
// Codes are ISO 3166-1 alpha-2; flags rendered via flagcdn.com so they look
// the same on Windows/macOS/Linux/mobile (Windows has no native flag emoji).
//
// Mirror of the COUNTRIES array in the Node `app.jsx` and the C# Countries
// dictionary in BadmintonTournament.Server/Persistence/Countries.cs — keep
// these in sync when adding a new entry.

import type { Country } from '../types';

export const COUNTRIES: ReadonlyArray<Country> = [
  { code: 'IN', name: 'India' },
  { code: 'CN', name: 'China' },
  { code: 'MY', name: 'Malaysia' },
  { code: 'ID', name: 'Indonesia' },
  { code: 'JP', name: 'Japan' },
  { code: 'KR', name: 'South Korea' },
  { code: 'TH', name: 'Thailand' },
  { code: 'TW', name: 'Chinese Taipei' },
  { code: 'HK', name: 'Hong Kong' },
  { code: 'SG', name: 'Singapore' },
  { code: 'VN', name: 'Vietnam' },
  { code: 'PH', name: 'Philippines' },
  { code: 'PK', name: 'Pakistan' },
  { code: 'BD', name: 'Bangladesh' },
  { code: 'LK', name: 'Sri Lanka' },
  { code: 'NP', name: 'Nepal' },
  { code: 'AE', name: 'United Arab Emirates' },
  { code: 'SA', name: 'Saudi Arabia' },
  { code: 'IL', name: 'Israel' },
  { code: 'IR', name: 'Iran' },
  { code: 'TR', name: 'Türkiye' },
  { code: 'EG', name: 'Egypt' },
  { code: 'NG', name: 'Nigeria' },
  { code: 'ZA', name: 'South Africa' },
  { code: 'DK', name: 'Denmark' },
  { code: 'GB', name: 'United Kingdom' },
  { code: 'FR', name: 'France' },
  { code: 'DE', name: 'Germany' },
  { code: 'ES', name: 'Spain' },
  { code: 'NL', name: 'Netherlands' },
  { code: 'IT', name: 'Italy' },
  { code: 'SE', name: 'Sweden' },
  { code: 'NO', name: 'Norway' },
  { code: 'FI', name: 'Finland' },
  { code: 'PL', name: 'Poland' },
  { code: 'RU', name: 'Russia' },
  { code: 'US', name: 'United States' },
  { code: 'CA', name: 'Canada' },
  { code: 'MX', name: 'Mexico' },
  { code: 'BR', name: 'Brazil' },
  { code: 'AR', name: 'Argentina' },
  { code: 'AU', name: 'Australia' },
  { code: 'NZ', name: 'New Zealand' },
];

// Alphabetical-by-name view of COUNTRIES for any UI that renders the list
// to a human (e.g. the player-setup country dropdown). Case- and diacritic-
// insensitive so "Türkiye" sorts adjacent to "T..." entries rather than at
// the end of the Latin range. Computed once at module load — the source
// list is static, so this is cheap and avoids re-sorting per render.
export const COUNTRIES_SORTED: ReadonlyArray<Country> = [...COUNTRIES].sort(
  (a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: 'base' }),
);

export const COUNTRY_BY_CODE: Record<string, Country> = Object.fromEntries(
  COUNTRIES.map((c) => [c.code, c]),
);

export function countryName(code: string | null | undefined): string {
  return COUNTRY_BY_CODE[(code || '').toUpperCase()]?.name || code || '';
}

export function flagURL(code: string | null | undefined, w: number = 80): string {
  return code ? `https://flagcdn.com/w${w}/${code.toLowerCase()}.png` : '';
}

// Master JSON stores player.country as { code, name } | null. Setup forms
// still use the bare code string locally (the <select> emits a code). This
// accessor handles both shapes so any read of player.country yields a code.
export function countryCode(c: Country | string | null | undefined): string {
  if (!c) return '';
  if (typeof c === 'string') return c.toUpperCase();
  return (c.code || '').toUpperCase();
}

// Build the canonical object form that the server expects on writes.
export function expandCountryClient(input: Country | string | null | undefined): Country | null {
  const code = countryCode(input);
  if (!code) return null;
  return { code, name: countryName(code) };
}
