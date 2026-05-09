import type { LiveStatus } from '../realtime';

// Compact connection-status chip. Renders inline in screen headers and
// footers — small, low-visual-weight when everything's healthy, slightly
// louder when reconnecting, and a high-contrast warning when terminally
// offline. The big full-width red banner that warns operators mid-match
// is a separate component (ConnectionBanner) — that one is mounted at the
// app root and shows up across every screen automatically.
//
// State semantics (mirrors realtime.ts):
//   live       — SignalR hub connected; writes are persisting.
//   connecting — auto-reconnect retrying. Transient; SignalR drops here
//                immediately after a network blip and usually recovers
//                within ~30 s.
//   offline    — terminal close (manual stop or repeated reconnect
//                failure). Operator action required to recover.
export function LiveIndicator({ status }: { status: LiveStatus }) {
  if (status === 'live') {
    return (
      <span className="inline-flex items-center gap-1.5 font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted">
        <span className="w-1.5 h-1.5 rounded-full bg-emerald-500" aria-hidden />
        Live · saved to shared drive
      </span>
    );
  }
  if (status === 'connecting') {
    return (
      <span className="inline-flex items-center gap-1.5 font-mono text-[10px] uppercase tracking-[0.25em] text-amber-600 dark:text-amber-400">
        <span className="w-1.5 h-1.5 rounded-full bg-amber-500 animate-pulse" aria-hidden />
        Connecting…
      </span>
    );
  }
  return (
    <span className="inline-flex items-center gap-1.5 font-mono text-[10px] uppercase tracking-[0.25em] font-bold text-red-600 dark:text-red-400">
      <span className="w-1.5 h-1.5 rounded-full bg-red-500 animate-pulse" aria-hidden />
      Server offline
    </span>
  );
}
