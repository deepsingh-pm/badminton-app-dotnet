// Short random id, base36-encoded, ~8 chars. Mirrors the Node version's
// helper exactly so generated ids look the same (`p_`, `m_`, `tm_`, `g_`,
// `trn_` prefixes are added at call sites).
export function uid(): string {
  return Math.random().toString(36).slice(2, 10);
}

export function groupLetter(i: number): string {
  return String.fromCharCode(65 + i);
}
