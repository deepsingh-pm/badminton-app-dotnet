import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { HomeScreen } from '../../screens/HomeScreen';
import { LiveIndicator } from '../LiveIndicator';

// Visual contract for the inline connection-status indicator. Three
// states, each with its own colour family and weight; the LIVE state
// carries a "saved to shared drive" subtext, the others do not — the
// state word IS the message.
//
// Tests use renderToStaticMarkup (no jsdom) — sufficient for static
// markup assertions and keeps the test setup minimal.

describe('LiveIndicator', () => {
  it('LIVE: bold "LIVE" + green dot + "saved to shared drive" subtext', () => {
    const html = renderToStaticMarkup(<LiveIndicator status="live" />);
    expect(html).toContain('>LIVE<');
    expect(html).toContain('saved to shared drive');
    // Visual escalation contract — pinned by class name so a future
    // tweak can't silently drop the bold/colour treatment.
    expect(html).toContain('font-bold');
    expect(html).toContain('bg-emerald-500');
    expect(html).toContain('text-emerald-700');
    // No alert role — LIVE is the calm, expected state.
    expect(html).not.toContain('role="alert"');
  });

  it('CONNECTING: bold "CONNECTING…" + amber pulsing dot + no subtext', () => {
    const html = renderToStaticMarkup(<LiveIndicator status="connecting" />);
    expect(html).toContain('CONNECTING');
    expect(html).toContain('font-bold');
    expect(html).toContain('bg-amber-500');
    expect(html).toContain('animate-pulse');
    // No "saved to shared drive" — the state word IS the message.
    expect(html).not.toContain('saved to shared drive');
    // No "Reconnected" wording — this is the only "we are reconnecting"
    // state and it must not imply a previous failure.
    expect(html).not.toMatch(/reconnected/i);
  });

  it('OFFLINE: high-contrast bold red message + pulsing dot + assertive role', () => {
    const html = renderToStaticMarkup(<LiveIndicator status="offline" />);
    expect(html).toContain('OFFLINE');
    expect(html).toContain('server not reachable');
    expect(html).toContain('font-bold');
    // Strongest visual escalation: red colour family + pulsing dot +
    // ring (the "slight glow" the spec called for) + assertive
    // assistive-tech announcement.
    expect(html).toContain('bg-red-500');
    expect(html).toContain('text-red-600');
    expect(html).toContain('animate-pulse');
    expect(html).toContain('ring-');
    expect(html).toContain('role="alert"');
  });

  it('the state word is visually larger than the surrounding header text', () => {
    // Header text on the home / setup screens uses text-[10px] or text-xs
    // (~10–12 px). The state word inside LiveIndicator must be at least
    // text-xs so it visually anchors at ~1.2× the smaller surrounding
    // labels. The "·" subtext keeps the smaller text-[10px].
    const html = renderToStaticMarkup(<LiveIndicator status="live" />);
    expect(html).toContain('text-xs');
    // text-[10px] only appears on the optional subtext, not on the state
    // word itself — the bold state span uses text-xs.
    expect(html).toMatch(/text-xs[^"]*font-bold/);
  });

  it('REGRESSION: never renders the word "Reconnected" — implies a prior failure on first connect', () => {
    for (const status of ['live', 'connecting', 'offline'] as const) {
      const html = renderToStaticMarkup(<LiveIndicator status={status} />);
      expect(html).not.toMatch(/reconnected/i);
    }
  });
});

describe('HomeScreen indicator placement', () => {
  // The previous home screen showed the LiveIndicator in a `<footer>`
  // while every other screen showed it in the header — the inconsistency
  // moved the eye between locations as the operator navigated. Pin the
  // current convention: indicator in the header, no footer.
  it('renders LiveIndicator inside the header section', () => {
    const html = renderToStaticMarkup(
      <HomeScreen
        state={null}
        liveStatus="live"
        onNew={() => {}}
        onNewDayMatch={() => {}}
        onOpen={() => {}}
        onDelete={() => {}}
      />,
    );
    // The indicator's distinctive markup must appear inside the
    // <header>...</header> block, not after it.
    const headerStart = html.indexOf('<header');
    const headerEnd = html.indexOf('</header>');
    expect(headerStart).toBeGreaterThan(-1);
    expect(headerEnd).toBeGreaterThan(headerStart);
    const headerHtml = html.slice(headerStart, headerEnd);
    expect(headerHtml).toContain('LIVE');
    expect(headerHtml).toContain('saved to shared drive');
  });

  it('REGRESSION: HomeScreen no longer carries a <footer> tag at all', () => {
    const html = renderToStaticMarkup(
      <HomeScreen
        state={null}
        liveStatus="live"
        onNew={() => {}}
        onNewDayMatch={() => {}}
        onOpen={() => {}}
        onDelete={() => {}}
      />,
    );
    expect(html).not.toContain('<footer');
  });
});
