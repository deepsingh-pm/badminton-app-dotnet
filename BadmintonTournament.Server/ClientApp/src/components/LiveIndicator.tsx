import type { LiveStatus } from '../realtime';

// Single inline connection-status indicator rendered in every screen's
// header. The state word ("LIVE" / "CONNECTING…" / "OFFLINE — server
// not reachable") is bolded and slightly larger than surrounding header
// text so it visually anchors at a glance — operators must see the
// state immediately, especially OFFLINE.
//
// State semantics (mirrors realtime.ts):
//   live       — SignalR hub connected; writes are persisting.
//   connecting — auto-reconnect retrying. Transient; SignalR drops
//                here immediately after a network blip and usually
//                recovers within ~30 s.
//   offline    — terminal close (manual stop or repeated reconnect
//                failure). Operator action required to recover.
//
// Visual contract:
//   - state word: text-xs, font-bold, status-coloured.
//   - subtext (LIVE only): regular weight, muted, smaller.
//   - dot: small coloured circle; pulses on connecting/offline.
//   - OFFLINE state has the strongest contrast — bright red, bold dot,
//     a faint glow via ring/text-shadow.
export function LiveIndicator({ status }: { status: LiveStatus }) {
  if (status === 'live') {
    return (
      <span className="inline-flex items-center gap-2 font-mono uppercase tracking-[0.25em]">
        <span className="w-2 h-2 rounded-full bg-emerald-500 shrink-0" aria-hidden />
        <span className="text-xs font-bold text-emerald-700 dark:text-emerald-400">LIVE</span>
        <span className="text-[10px] font-normal text-ink-muted hidden sm:inline">· saved to shared drive</span>
      </span>
    );
  }
  if (status === 'connecting') {
    return (
      <span className="inline-flex items-center gap-2 font-mono uppercase tracking-[0.25em]">
        <span className="w-2 h-2 rounded-full bg-amber-500 animate-pulse shrink-0" aria-hidden />
        <span className="text-xs font-bold text-amber-700 dark:text-amber-400">CONNECTING…</span>
      </span>
    );
  }
  // offline
  return (
    <span className="inline-flex items-center gap-2 font-mono uppercase tracking-[0.25em]" role="alert" aria-live="assertive">
      <span className="w-2 h-2 rounded-full bg-red-500 ring-2 ring-red-500/40 animate-pulse shrink-0" aria-hidden />
      <span className="text-xs font-bold text-red-600 dark:text-red-500" style={{ textShadow: '0 0 1px rgba(220, 38, 38, 0.4)' }}>
        OFFLINE — server not reachable
      </span>
    </span>
  );
}
