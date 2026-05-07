import { Sparkles, Wifi, WifiOff } from 'lucide-react';
import type { LiveStatus } from '../realtime';

// Mirrors the Node home-screen footer: Wifi icon + "Live · saved to shared
// drive" when connected, Sparkles + "Connecting…" while reconnecting,
// WifiOff + "Server offline" when terminally closed.
export function LiveIndicator({ status }: { status: LiveStatus }) {
  return (
    <span className="inline-flex items-center gap-1.5 font-mono text-[10px] uppercase tracking-[0.25em] text-ink-muted">
      {status === 'live' ? (
        <>
          <Wifi className="w-3 h-3 text-ink" />
          Live · saved to shared drive
        </>
      ) : status === 'connecting' ? (
        <>
          <Sparkles className="w-3 h-3" />
          Connecting…
        </>
      ) : (
        <>
          <WifiOff className="w-3 h-3 text-live" />
          Server offline
        </>
      )}
    </span>
  );
}
