// Discriminated union of every navigable view in the app. Mirrors the
// `view` state object in Node's app.jsx App() — name + per-view fields.
//
// `score`'s returnTo lets the scoring screen pop back to either the home
// list or the tournament detail it was launched from, matching Node.

export type View =
  | { name: 'home' }
  | { name: 'setup' }
  | { name: 'dayMatchSetup' }
  | { name: 'tournament'; id: string }
  | { name: 'score'; tournamentId: string; matchId: string; returnTo: View }
  | { name: 'defaults' };

export type ViewName = View['name'];
