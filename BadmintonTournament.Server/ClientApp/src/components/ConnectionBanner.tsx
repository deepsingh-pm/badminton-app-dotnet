import { AlertTriangle, CheckCircle2 } from 'lucide-react';
import type { LiveStatus } from '../realtime';

// Connection-state mode that drives the full-width banner. Distinct from
// LiveStatus because it has one extra value (`reconnected`) that exists
// purely as a transient acknowledgement — App.tsx flips into it for a
// few seconds after offline → live and then back to no-banner.
export type BannerMode = 'hidden' | 'offline' | 'reconnected';

// Pure helper: given the previous and current LiveStatus, decide whether
// a reconnect transition just happened. Used by App.tsx + tests.
export function isReconnectTransition(prev: LiveStatus | null, curr: LiveStatus): boolean {
  if (prev === null) return false;
  if (curr !== 'live') return false;
  return prev === 'offline' || prev === 'connecting';
}

// Pure helper: compute the banner mode from a LiveStatus + a "we just
// reconnected" flag App.tsx tracks separately. Centralised so tests pin
// the priority (offline always wins over reconnected — if the connection
// has dropped again the banner reflects current reality, not a stale
// "reconnected" flash).
export function bannerModeFor(status: LiveStatus, recentlyReconnected: boolean): BannerMode {
  if (status === 'offline') return 'offline';
  if (status === 'live' && recentlyReconnected) return 'reconnected';
  return 'hidden';
}

// Full-width sticky-top banner. Renders nothing when mode is 'hidden';
// shows a pulsing red warning when the server is terminally offline;
// shows a brief green acknowledgement when service has just resumed
// after an outage. Designed to be mounted once at the app root and
// stay visible across every screen — operators see the same warning
// regardless of where they navigate.
export function ConnectionBanner({ mode }: { mode: BannerMode }) {
  if (mode === 'hidden') return null;
  if (mode === 'offline') {
    return (
      <div
        role="alert"
        aria-live="assertive"
        className="sticky top-0 z-50 w-full bg-red-600 text-white animate-pulse"
      >
        <div className="max-w-6xl mx-auto px-4 py-2 flex items-center gap-2 font-mono text-xs uppercase tracking-widest font-bold">
          <AlertTriangle className="w-4 h-4 shrink-0" aria-hidden />
          <span>Server offline — your last actions may not be saved</span>
        </div>
      </div>
    );
  }
  // 'reconnected'
  return (
    <div
      role="status"
      aria-live="polite"
      className="sticky top-0 z-50 w-full bg-emerald-600 text-white"
    >
      <div className="max-w-6xl mx-auto px-4 py-2 flex items-center gap-2 font-mono text-xs uppercase tracking-widest font-bold">
        <CheckCircle2 className="w-4 h-4 shrink-0" aria-hidden />
        <span>Reconnected — syncing…</span>
      </div>
    </div>
  );
}
