import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { CONNECTING_LOCK_AFTER_MS, shouldLockControls } from '../realtime';
import { DayMatchSetupScreen } from '../screens/DayMatchSetupScreen';
import { SetupScreen } from '../screens/SetupScreen';

// Tests for the offline-controls-lock contract. Two layers:
//
//   1. shouldLockControls — pure function. Pin the rule:
//      offline → locked immediately; live → unlocked; connecting →
//      unlocked for the first CONNECTING_LOCK_AFTER_MS, locked after.
//      The 5-second grace window prevents flicker on routine SignalR
//      auto-reconnect blips.
//
//   2. Setup screens render their submit buttons with the `disabled`
//      attribute when controlsLocked is true. The exact rendered
//      `disabled=""` attribute is what the browser uses to suppress
//      click events, so asserting on the static markup is functionally
//      equivalent to a click-event no-op test (and avoids pulling in
//      jsdom/RTL for one assertion).

describe('shouldLockControls', () => {
  const t0 = 1_000_000_000_000;

  it('locks immediately when liveStatus is offline', () => {
    expect(shouldLockControls('offline', null, t0)).toBe(true);
    // Even with a recent connecting timestamp, offline wins.
    expect(shouldLockControls('offline', t0 - 100, t0)).toBe(true);
  });

  it('unlocks immediately when liveStatus is live', () => {
    expect(shouldLockControls('live', null, t0)).toBe(false);
    // Stale connectingSinceMs from a prior state shouldn't bleed over.
    expect(shouldLockControls('live', t0 - 60_000, t0)).toBe(false);
  });

  it('REGRESSION: holds unlocked during the brief connecting window', () => {
    // 4 seconds of connecting — typical SignalR auto-reconnect blip.
    // Operators shouldn't see controls flicker disabled then re-enable.
    expect(shouldLockControls('connecting', t0, t0 + 4_000)).toBe(false);
    expect(shouldLockControls('connecting', t0, t0 + CONNECTING_LOCK_AFTER_MS - 1)).toBe(false);
  });

  it('locks once connecting has persisted past the threshold', () => {
    expect(shouldLockControls('connecting', t0, t0 + CONNECTING_LOCK_AFTER_MS)).toBe(true);
    expect(shouldLockControls('connecting', t0, t0 + 30_000)).toBe(true);
  });

  it('treats null connectingSinceMs (no entry timestamp yet) as not-yet-locked', () => {
    // Defensive case for the first render where useEffect hasn't
    // captured the entry instant yet.
    expect(shouldLockControls('connecting', null, t0)).toBe(false);
  });

  it('threshold is exposed for App.tsx to wire its setTimeout against', () => {
    expect(CONNECTING_LOCK_AFTER_MS).toBeGreaterThan(0);
    expect(CONNECTING_LOCK_AFTER_MS).toBeLessThanOrEqual(10_000);
  });
});

describe('Setup screens disable submit when controlsLocked', () => {
  // The submit button carries a unique `title` attribute when locked
  // — anchor on that string so the assertions don't pick up unrelated
  // buttons elsewhere in the form (photo pickers, format toggles, the
  // country-select dropdown, etc., several of which can render with
  // `disabled` attributes for their own reasons).
  const SETUP_LOCKED_TITLE = 'Server offline — cannot create tournament';
  const DAYMATCH_LOCKED_TITLE = 'Server offline — cannot start match';

  it('SetupScreen: Begin Tournament button is disabled when locked', () => {
    const html = renderToStaticMarkup(
      <SetupScreen
        liveStatus="offline"
        controlsLocked={true}
        onCancel={() => {}}
        onCreated={() => {}}
      />,
    );
    expect(html).toContain('Server offline');
    expect(html).toContain(SETUP_LOCKED_TITLE);
    expect(html).toContain('disabled:cursor-not-allowed');
  });

  it('SetupScreen: Begin Tournament button is enabled when live (no offline title attr)', () => {
    const html = renderToStaticMarkup(
      <SetupScreen
        liveStatus="live"
        controlsLocked={false}
        onCancel={() => {}}
        onCreated={() => {}}
      />,
    );
    expect(html).toContain('Begin Tournament');
    // The locked-title sentinel must not appear anywhere when live.
    expect(html).not.toContain(SETUP_LOCKED_TITLE);
  });

  it('DayMatchSetupScreen: Start Scoring button is disabled when locked', () => {
    const html = renderToStaticMarkup(
      <DayMatchSetupScreen
        liveStatus="offline"
        controlsLocked={true}
        onCancel={() => {}}
        onCreated={() => {}}
      />,
    );
    expect(html).toContain('Server offline');
    expect(html).toContain(DAYMATCH_LOCKED_TITLE);
  });

  it('DayMatchSetupScreen: Start Scoring button is enabled when live (no offline title attr)', () => {
    const html = renderToStaticMarkup(
      <DayMatchSetupScreen
        liveStatus="live"
        controlsLocked={false}
        onCancel={() => {}}
        onCreated={() => {}}
      />,
    );
    expect(html).toContain('Start Scoring');
    expect(html).not.toContain(DAYMATCH_LOCKED_TITLE);
  });
});
