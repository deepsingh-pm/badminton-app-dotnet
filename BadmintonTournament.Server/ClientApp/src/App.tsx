import { useCallback, useEffect, useRef, useState } from 'react';
import { ConnectionBanner, bannerModeFor, isReconnectTransition } from './components/ConnectionBanner';
import { DayMatchSetupScreen } from './screens/DayMatchSetupScreen';
import { HomeScreen } from './screens/HomeScreen';
import { ScoringScreen } from './screens/ScoringScreen';
import { SetupScreen } from './screens/SetupScreen';
import { TournamentScreen } from './screens/TournamentScreen';
import { deleteTournament, loadState } from './lib/storage';
import { useHubConnection, useHubEvents, type HubEventName, type LiveStatus } from './realtime';
import type { MasterState } from './types';
import type { View } from './view';

// All hub events that should trigger a state refetch. `meta`/`player` change
// roster + defaults; `tournament`/`deleted` change tournaments + matches;
// `live` changes the live pointer. The screens read from the same shared
// state slice, so any of these warrants a refresh.
const HUB_EVENTS = ['tournament', 'deleted', 'player', 'meta', 'live'] as const satisfies readonly HubEventName[];

export default function App() {
  const [view, setView] = useState<View>({ name: 'home' });
  const [state, setState] = useState<MasterState | null>(null);
  const { hub, liveStatus } = useHubConnection();

  // Debounced refetch — coalesces a burst of hub events (e.g. PUT
  // tournament fires both `live` and `tournament`) into one /api/state
  // round trip. ~100 ms is short enough to feel real-time.
  const refetchTimer = useRef<number | null>(null);
  const refetch = useCallback(async () => {
    const s = await loadState();
    setState(s);
  }, []);

  const scheduleRefetch = useCallback(() => {
    if (refetchTimer.current !== null) {
      window.clearTimeout(refetchTimer.current);
    }
    refetchTimer.current = window.setTimeout(() => {
      refetchTimer.current = null;
      void refetch();
    }, 100);
  }, [refetch]);

  // Initial load.
  useEffect(() => {
    void refetch();
  }, [refetch]);

  // Connection-banner state. Tracks the previous liveStatus so we can
  // detect offline → live transitions (hub auto-reconnect succeeded, or
  // a manual reload reconnected the SignalR client) and:
  //   1. Show the green "Reconnected — syncing…" banner for ~3 seconds
  //      so the operator sees an explicit acknowledgement.
  //   2. Trigger an /api/state refetch — the hub-event refetches we
  //      missed during the outage are gone, so we resync from a fresh
  //      snapshot rather than relying on broadcasts that already fired.
  const prevLiveStatusRef = useRef<LiveStatus | null>(null);
  const [recentlyReconnected, setRecentlyReconnected] = useState(false);
  useEffect(() => {
    const prev = prevLiveStatusRef.current;
    if (isReconnectTransition(prev, liveStatus)) {
      setRecentlyReconnected(true);
      void refetch();
      const t = window.setTimeout(() => setRecentlyReconnected(false), 3000);
      prevLiveStatusRef.current = liveStatus;
      return () => window.clearTimeout(t);
    }
    prevLiveStatusRef.current = liveStatus;
    // If we drop back to offline / connecting while the reconnected
    // toast is still up, clear it — current reality wins over the
    // stale acknowledgement.
    if (liveStatus !== 'live' && recentlyReconnected) setRecentlyReconnected(false);
  }, [liveStatus, refetch, recentlyReconnected]);

  const bannerMode = bannerModeFor(liveStatus, recentlyReconnected);

  // Refresh on focus — handy if the network dropped while the tab was
  // backgrounded; we'd be stuck on stale data otherwise.
  useEffect(() => {
    const onFocus = () => void refetch();
    window.addEventListener('focus', onFocus);
    return () => window.removeEventListener('focus', onFocus);
  }, [refetch]);

  useHubEvents(
    hub,
    HUB_EVENTS,
    useCallback(
      (_name: HubEventName, _payload: unknown) => {
        scheduleRefetch();
      },
      [scheduleRefetch],
    ),
  );

  const goHome = useCallback(() => setView({ name: 'home' }), []);

  return (
    <div className="font-body min-h-screen w-full text-ink bg-bg no-tap relative">
      <div className="grain absolute inset-0 pointer-events-none opacity-60" />
      {/* Connection banner is rendered above the grain layer so the
          full-width red warning is unmistakable mid-match. Sticky-top
          inside this wrapper so it stays visible while content scrolls. */}
      <ConnectionBanner mode={bannerMode} />
      <div className="relative">
        {view.name === 'home' && (
          <HomeScreen
            state={state}
            liveStatus={liveStatus}
            onNew={() => setView({ name: 'setup' })}
            onNewDayMatch={() => setView({ name: 'dayMatchSetup' })}
            onOpen={(item) => {
              if (item.type === 'dayMatch' && item.matchId) {
                setView({
                  name: 'score',
                  tournamentId: item.id,
                  matchId: item.matchId,
                  returnTo: { name: 'home' },
                });
              } else {
                setView({ name: 'tournament', id: item.id });
              }
            }}
            onDelete={async (id) => {
              await deleteTournament(id);
              // Hub `deleted` event will trigger a refetch; nothing else to do.
            }}
          />
        )}
        {view.name === 'setup' && (
          <SetupScreen
            liveStatus={liveStatus}
            onCancel={goHome}
            onCreated={(t) => {
              // Optimistically jump straight to the tournament view; the
              // SignalR refetch will populate the cached state shortly.
              setView({ name: 'tournament', id: t.id });
            }}
          />
        )}
        {view.name === 'dayMatchSetup' && (
          <DayMatchSetupScreen
            liveStatus={liveStatus}
            onCancel={goHome}
            onCreated={(t, matchId) => {
              setView({
                name: 'score',
                tournamentId: t.id,
                matchId,
                returnTo: { name: 'home' },
              });
            }}
          />
        )}
        {view.name === 'tournament' && (
          <TournamentScreen
            id={view.id}
            state={state}
            liveStatus={liveStatus}
            onBack={goHome}
            onScore={(matchId) =>
              setView({
                name: 'score',
                tournamentId: view.id,
                matchId,
                returnTo: { name: 'tournament', id: view.id },
              })
            }
          />
        )}
        {view.name === 'score' && (
          <ScoringScreen
            tournamentId={view.tournamentId}
            matchId={view.matchId}
            state={state}
            liveStatus={liveStatus}
            onBack={() => setView(view.returnTo)}
          />
        )}
        {view.name === 'defaults' && (
          // Defaults is normally an overlay launched from HomeScreen; the
          // dedicated view exists for direct nav (deep link / future router).
          <HomeScreen
            state={state}
            liveStatus={liveStatus}
            onNew={() => setView({ name: 'setup' })}
            onNewDayMatch={() => setView({ name: 'dayMatchSetup' })}
            onOpen={() => setView({ name: 'home' })}
            onDelete={() => setView({ name: 'home' })}
          />
        )}
      </div>
    </div>
  );
}
