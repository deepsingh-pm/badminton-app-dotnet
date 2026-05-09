// SignalR client wiring. Mirrors the Node SSE channel from server.js
// (`/api/events`) — same event names, same payload shapes. The .NET hub is
// at /hubs/events; see EventsHub.cs for the contract.

import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { useEffect, useRef, useState } from 'react';

export type LiveStatus = 'connecting' | 'live' | 'offline';

// How long we tolerate a `connecting` state before treating the server
// as effectively offline for control-disable purposes. SignalR's default
// auto-reconnect retries at 0 / 2 / 10 / 30 s — most healthy network
// blips recover in well under 5 s. Beyond that we err on the side of
// "tell the operator the controls are locked" so they don't bang on
// unresponsive buttons.
export const CONNECTING_LOCK_AFTER_MS = 5000;

// Pure helper exported so tests can pin the rule without standing up
// the realtime hook. `connectingSinceMs` is the wall-clock instant the
// status entered 'connecting' (used to compute elapsed); pass null /
// undefined when the current status isn't 'connecting'.
export function shouldLockControls(
  liveStatus: LiveStatus,
  connectingSinceMs: number | null,
  nowMs: number,
): boolean {
  if (liveStatus === 'offline') return true;
  if (liveStatus === 'live') return false;
  // connecting: lock once we've been in this state past the threshold.
  if (connectingSinceMs === null) return false;
  return nowMs - connectingSinceMs >= CONNECTING_LOCK_AFTER_MS;
}

// All event names the server broadcasts (mirrored from EventsHub.cs comment block).
export type HubEventName = 'tournament' | 'deleted' | 'player' | 'live' | 'meta';

// Builds a HubConnection with auto-reconnect. Caller owns starting it.
// Re-uses the same URL for both dev (Vite + YARP forward to ASP.NET) and
// production (same-origin SPA hosting).
export function buildHub(): HubConnection {
  return new HubConnectionBuilder()
    .withUrl('/hubs/events')
    .withAutomaticReconnect()
    .configureLogging(LogLevel.Warning)
    .build();
}

// Connect once and return the started connection. Callers handle errors;
// the App shell uses useHubConnection() below for the React-friendly form.
export async function connectHub(): Promise<HubConnection> {
  const hub = buildHub();
  await hub.start();
  return hub;
}

// React hook: starts a single HubConnection on mount, exposes its current
// liveStatus, and disposes on unmount. The `hub` returned is null until the
// initial start completes; useHubEvents tolerates that.
export function useHubConnection(): { hub: HubConnection | null; liveStatus: LiveStatus } {
  const [hub, setHub] = useState<HubConnection | null>(null);
  const [liveStatus, setLiveStatus] = useState<LiveStatus>('connecting');

  useEffect(() => {
    let cancelled = false;
    const connection = buildHub();

    // Lifecycle: 'live' once the initial start succeeds; 'connecting' while
    // auto-reconnect is retrying; 'offline' when the connection terminally
    // closes (manual stop or repeated reconnect failure).
    connection.onreconnecting(() => setLiveStatus('connecting'));
    connection.onreconnected(() => setLiveStatus('live'));
    connection.onclose(() => setLiveStatus('offline'));

    (async () => {
      try {
        await connection.start();
        if (cancelled) {
          await connection.stop().catch(() => {});
          return;
        }
        setHub(connection);
        setLiveStatus(connection.state === HubConnectionState.Connected ? 'live' : 'connecting');
      } catch {
        if (!cancelled) setLiveStatus('offline');
      }
    })();

    return () => {
      cancelled = true;
      connection.stop().catch(() => {});
    };
  }, []);

  return { hub, liveStatus };
}

// Subscribe to one or more hub events. The `handler` ref is updated on
// every render so callers can inline closures without paying for re-binding;
// only the event-name set drives subscribe/unsubscribe churn.
export function useHubEvents(
  hub: HubConnection | null,
  eventNames: readonly HubEventName[],
  handler: (eventName: HubEventName, payload: unknown) => void,
): void {
  const handlerRef = useRef(handler);
  useEffect(() => {
    handlerRef.current = handler;
  }, [handler]);

  // Stable cache key for the names array — guards against new []s on every
  // render triggering subscribe/unsubscribe churn.
  const namesKey = eventNames.join('|');

  useEffect(() => {
    if (!hub) return;
    const bindings: Array<{ name: HubEventName; cb: (payload: unknown) => void }> = [];
    for (const name of eventNames) {
      const cb = (payload: unknown) => handlerRef.current(name, payload);
      hub.on(name, cb);
      bindings.push({ name, cb });
    }
    return () => {
      for (const { name, cb } of bindings) hub.off(name, cb);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [hub, namesKey]);
}
