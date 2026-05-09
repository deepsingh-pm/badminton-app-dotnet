import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { bannerModeFor, ConnectionBanner, isReconnectTransition } from '../ConnectionBanner';
import { LiveIndicator } from '../LiveIndicator';
import type { LiveStatus } from '../../realtime';

// Pure-function and shallow-render tests for the connection-state UI.
// Two layers:
//   * isReconnectTransition + bannerModeFor — pure logic; pin the
//     priority rules so a future tweak can't silently flip them.
//   * LiveIndicator + ConnectionBanner — render with each LiveStatus /
//     BannerMode and assert the operator-visible text is present.
//     We use renderToStaticMarkup (no DOM, no jsdom) — sufficient for
//     "the offline indicator is visible" style assertions and avoids
//     pulling in React Testing Library for this commit.

describe('isReconnectTransition', () => {
  it('returns false on the first render (no prev)', () => {
    expect(isReconnectTransition(null, 'live')).toBe(false);
    expect(isReconnectTransition(null, 'connecting')).toBe(false);
    expect(isReconnectTransition(null, 'offline')).toBe(false);
  });

  it('flags offline -> live as a reconnect', () => {
    expect(isReconnectTransition('offline', 'live')).toBe(true);
  });

  it('flags connecting -> live as a reconnect', () => {
    // Auto-reconnect succeeded mid-flight without ever hitting offline.
    expect(isReconnectTransition('connecting', 'live')).toBe(true);
  });

  it('does NOT flag live -> live as a reconnect', () => {
    expect(isReconnectTransition('live', 'live')).toBe(false);
  });

  it('does NOT flag transitions away from live as reconnect', () => {
    expect(isReconnectTransition('live', 'connecting')).toBe(false);
    expect(isReconnectTransition('live', 'offline')).toBe(false);
    expect(isReconnectTransition('connecting', 'offline')).toBe(false);
  });
});

describe('bannerModeFor', () => {
  it('returns "offline" whenever the current status is offline, even mid-reconnect-toast', () => {
    // Priority rule: current reality wins over a stale "we just
    // reconnected" flag — if the connection has dropped again we
    // surface the warning, not the green flash.
    expect(bannerModeFor('offline', false)).toBe('offline');
    expect(bannerModeFor('offline', true)).toBe('offline');
  });

  it('returns "reconnected" only when live AND recentlyReconnected', () => {
    expect(bannerModeFor('live', true)).toBe('reconnected');
  });

  it('returns "hidden" for live without reconnect, and for connecting', () => {
    expect(bannerModeFor('live', false)).toBe('hidden');
    expect(bannerModeFor('connecting', false)).toBe('hidden');
    expect(bannerModeFor('connecting', true)).toBe('hidden');
  });
});

describe('LiveIndicator', () => {
  it.each([
    ['live' as LiveStatus, 'Live · saved to shared drive'],
    ['connecting' as LiveStatus, 'Connecting'],
    ['offline' as LiveStatus, 'Server offline'],
  ])('renders the %s state with its operator-visible label', (status, expectedLabel) => {
    const html = renderToStaticMarkup(<LiveIndicator status={status} />);
    expect(html).toContain(expectedLabel);
  });

  it('flags the offline state with a higher-contrast colour class than live', () => {
    // Pin the visual escalation: offline must be visually louder.
    // We assert via Tailwind class-name presence — implementation-coupled
    // but cheap; if the styling shifts, update both at once.
    const liveHtml = renderToStaticMarkup(<LiveIndicator status="live" />);
    const offlineHtml = renderToStaticMarkup(<LiveIndicator status="offline" />);
    expect(liveHtml).toContain('bg-emerald-500');
    expect(offlineHtml).toContain('bg-red-500');
    expect(offlineHtml).toContain('animate-pulse');
  });
});

describe('ConnectionBanner', () => {
  it('renders nothing when mode is hidden', () => {
    const html = renderToStaticMarkup(<ConnectionBanner mode="hidden" />);
    expect(html).toBe('');
  });

  it('REGRESSION: shows the operator-visible offline warning so it is impossible to miss mid-match', () => {
    const html = renderToStaticMarkup(<ConnectionBanner mode="offline" />);
    expect(html).toContain('Server offline');
    expect(html).toContain('your last actions may not be saved');
    // Sticky-to-top + pulsing — the visual escalation that distinguishes
    // this from the small inline chip.
    expect(html).toContain('sticky');
    expect(html).toContain('animate-pulse');
    // Accessibility: assistive tech should announce this.
    expect(html).toContain('role="alert"');
  });

  it('REGRESSION: shows the brief reconnected acknowledgement when service has just resumed', () => {
    const html = renderToStaticMarkup(<ConnectionBanner mode="reconnected" />);
    expect(html).toContain('Reconnected');
    expect(html).toContain('syncing');
    // Status (polite), not alert (assertive) — the reconnection toast
    // shouldn't interrupt screen-reader flow.
    expect(html).toContain('role="status"');
  });
});
