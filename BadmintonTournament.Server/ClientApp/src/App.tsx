import { useCallback, useState } from 'react';
import { HomeScreen } from './screens/HomeScreen';
import { PlaceholderScreen } from './screens/PlaceholderScreen';
import { useHubConnection, useHubEvents, type HubEventName } from './realtime';
import type { View } from './view';

// Top-level shell: owns the view-state machine, the SignalR connection,
// and a refresh tick that's bumped on every hub event so children can
// `useEffect(..., [liveTick])` to re-fetch their slice of state. Mirrors
// the equivalent App() in Node's app.jsx.
const HUB_EVENTS = ['tournament', 'deleted', 'player', 'live', 'meta'] as const satisfies readonly HubEventName[];

export default function App() {
  const [view, setView] = useState<View>({ name: 'home' });
  const { hub, liveStatus } = useHubConnection();
  const [liveTick, setLiveTick] = useState(0);

  // For the foundation prompt this is the only consumer — nothing more
  // to do beyond bumping the tick. Real screens will subscribe to the
  // tick (and/or read the payload) to refetch when relevant events fire.
  useHubEvents(hub, HUB_EVENTS, useCallback((name, payload) => {
    setLiveTick((n) => n + 1);
    // eslint-disable-next-line no-console
    console.debug('[hub]', name, payload);
  }, []));

  const goHome = useCallback(() => setView({ name: 'home' }), []);

  return (
    <div className="font-body min-h-screen w-full text-ink bg-bg no-tap relative">
      <div className="grain absolute inset-0 pointer-events-none opacity-60" />
      <div className="relative">
        {view.name === 'home' && (
          <HomeScreen
            liveStatus={liveStatus}
            onNew={() => setView({ name: 'setup' })}
            onNewDayMatch={() => setView({ name: 'dayMatchSetup' })}
            onOpenDefaults={() => setView({ name: 'defaults' })}
            onOpenTournamentDemo={() => setView({ name: 'tournament', id: 'demo-tournament' })}
            onOpenScoreDemo={() =>
              setView({
                name: 'score',
                tournamentId: 'demo-tournament',
                matchId: 'demo-match',
                returnTo: { name: 'home' },
              })
            }
          />
        )}
        {view.name === 'setup' && (
          <PlaceholderScreen
            title="New Tournament"
            subtitle="setup view"
            onBack={goHome}
          />
        )}
        {view.name === 'dayMatchSetup' && (
          <PlaceholderScreen
            title="Quick Match"
            subtitle="dayMatchSetup view"
            onBack={goHome}
          />
        )}
        {view.name === 'tournament' && (
          <PlaceholderScreen
            title="Tournament"
            subtitle={`tournament view · id=${view.id}`}
            onBack={goHome}
          />
        )}
        {view.name === 'score' && (
          <PlaceholderScreen
            title="Scoring"
            subtitle={`score view · tournament=${view.tournamentId} · match=${view.matchId}`}
            onBack={() => setView(view.returnTo)}
          />
        )}
        {view.name === 'defaults' && (
          <PlaceholderScreen
            title="Match Defaults"
            subtitle="defaults view"
            onBack={goHome}
          />
        )}
      </div>
      {/* Foundation-mode breadcrumb so the live-tick + hub plumbing is
          visible without opening DevTools. The next prompt's HomeScreen
          will surface this through its own UI; non-home views can stay
          chrome-free. */}
      {import.meta.env.DEV && (
        <div className="fixed bottom-2 right-2 font-mono text-[10px] uppercase tracking-widest text-ink-muted bg-surface/80 backdrop-blur px-2 py-1 border border-border">
          tick:{liveTick} · {liveStatus}
        </div>
      )}
    </div>
  );
}
