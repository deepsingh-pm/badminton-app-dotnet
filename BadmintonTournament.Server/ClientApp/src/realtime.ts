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
