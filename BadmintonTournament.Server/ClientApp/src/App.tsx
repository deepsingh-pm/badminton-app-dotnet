import { useCallback, useEffect, useRef, useState } from 'react';
import { DayMatchSetupScreen } from './screens/DayMatchSetupScreen';
import { HomeScreen } from './screens/HomeScreen';
import { ScoringScreen } from './screens/ScoringScreen';
import { SetupScreen } from './screens/SetupScreen';
import { TournamentScreen } from './screens/TournamentScreen';
import { deleteTournament, loadState } from './lib/storage';
import { CONNECTING_LOCK_AFTER_MS, useHubConnection, useHubEvents, type HubEventName } from './realtime';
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

  // Snapshot resync after any non-live → live transition. Hub events
  // emitted during the outage are gone (SignalR doesn't replay them),
  // so we pull a fresh /api/state to recover whatever we missed. No
  // user-visible toast — the LiveIndicator's transition back to LIVE
  // is the operator-visible signal.
  const prevLiveStatusRef = useRef<string | null>(null);
  useEffect(() => {
    const prev = prevLiveStatusRef.current;
    if (prev !== null && prev !== 'live' && liveStatus === 'live') {
      void refetch();
    }
    prevLiveStatusRef.current = liveStatus;
  }, [liveStatus, refetch]);

  // controlsLocked = true when the operator's taps would silently
  // no-op (the persist() chain refuses to update local state when
  // saveTournament fails, which it will when the server is offline).
  // Locking is immediate on `offline`; on `connecting` we wait
  // CONNECTING_LOCK_AFTER_MS so a sub-5s blip doesn't flicker the
  // disabled state during routine SignalR auto-reconnects.
  const [controlsLocked, setControlsLocked] = useState(false);
  useEffect(() => {
    if (liveStatus === 'offline') {
      setControlsLocked(true);
      return;
    }
    if (liveStatus === 'live') {
      setControlsLocked(false);
      return;
    }
    // connecting — escalate to locked after the threshold.
    const t = window.setTimeout(() => setControlsLocked(true), CONNECTING_LOCK_AFTER_MS);
    return () => window.clearTimeout(t);
  }, [liveStatus]);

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
            controlsLocked={controlsLocked}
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
            controlsLocked={controlsLocked}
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
            controlsLocked={controlsLocked}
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
