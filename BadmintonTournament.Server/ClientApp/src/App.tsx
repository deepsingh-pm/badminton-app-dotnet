import { useCallback, useEffect, useRef, useState } from 'react';
import { DayMatchSetupScreen } from './screens/DayMatchSetupScreen';
import { HomeScreen } from './screens/HomeScreen';
import { ScoringScreen } from './screens/ScoringScreen';
import { SetupScreen } from './screens/SetupScreen';
import { TournamentScreen } from './screens/TournamentScreen';
import { deleteTournament, loadState } from './lib/storage';
import { useHubConnection, useHubEvents, type HubEventName } from './realtime';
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
