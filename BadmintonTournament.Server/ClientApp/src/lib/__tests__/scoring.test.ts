import { describe, expect, it } from 'vitest';
import { deriveScorersFromServers, nextServerFor, undoLastRally } from '../scoring';
import type { WorkingTeam } from '../pack';

// Minimal team shape — only playerIds matter for service-side resolution.
const teamA = (): WorkingTeam => ({
  id: 'tm_a',
  label: 'A',
  seed: 1,
  playerIds: ['p_a1', 'p_a2'],
  players: ['A1', 'A2'],
});
const teamB = (): WorkingTeam => ({
  id: 'tm_b',
  label: 'B',
  seed: 2,
  playerIds: ['p_b1', 'p_b2'],
  players: ['B1', 'B2'],
});

describe('deriveScorersFromServers', () => {
  it('returns [] for an empty service log', () => {
    expect(deriveScorersFromServers([], 'p_a1', teamA(), teamB())).toEqual([]);
  });

  // The exact bug the user reported: A scores four, B scores one (final
  // A=4, B=1). With singles service rules, the rally a non-server scores
  // flips service. Service log:
  //   rally 0  served by p_a1, A scored → service stays with A
  //   rally 1  served by p_a1, A scored → stays
  //   rally 2  served by p_a1, A scored → stays
  //   rally 3  served by p_a1, A scored → stays
  //   rally 4  served by p_a1, B scored → service flips to B (p_b1)
  // Post-rally next server is p_b1 (B's first player by score-parity).
  it('REGRESSION: detects the rally that flipped service in the A=4,B=1 sequence', () => {
    const servers = ['p_a1', 'p_a1', 'p_a1', 'p_a1', 'p_a1'];
    const scorers = deriveScorersFromServers(servers, 'p_b1', teamA(), teamB());
    expect(scorers).toEqual(['A', 'A', 'A', 'A', 'B']);
  });

  it('singles: detects every rally that flipped service', () => {
    // A serves, A loses (B scores) → B serves, B loses (A scores) → A serves...
    const servers = ['p_a1', 'p_b1', 'p_a1', 'p_b1'];
    const scorers = deriveScorersFromServers(servers, 'p_a1', teamA(), teamB());
    expect(scorers).toEqual(['B', 'A', 'B', 'A']);
  });

  it('doubles: partner switch on the SAME team counts as service retained', () => {
    // p_a1 serves rally 0 → A wins → p_a1 keeps serving... but in doubles
    // the rotation can hand to the partner. Either way, both servers
    // resolve to side A, so the scorer for rally 0 is A (server side).
    const servers = ['p_a1', 'p_a2', 'p_b1'];
    // Rally 0: a1 → a2 → both side A → A scored. Rally 1: a2 → b1, A → B
    // → service flipped → B scored. Rally 2: b1 → next-server. We pass
    // p_a1 as the post-rally server, so service flipped back to A → A
    // scored.
    const scorers = deriveScorersFromServers(servers, 'p_a1', teamA(), teamB());
    expect(scorers).toEqual(['A', 'B', 'A']);
  });

  it('treats unknown post-rally next server as service-retained', () => {
    // Game just won, server cleared (null). Last rally is a best-effort
    // attribution — caller surfaces this only via the legacy fallback,
    // and undo across game boundaries is guarded against.
    const servers = ['p_a1', 'p_a1'];
    const scorers = deriveScorersFromServers(servers, null, teamA(), teamB());
    expect(scorers).toEqual(['A', 'A']);
  });

  it('handles a server that does not resolve to either team without throwing', () => {
    // Defensive: malformed master state with a stale server id. Returns a
    // best-effort scorer rather than blowing up the undo button.
    const servers = ['p_unknown'];
    const scorers = deriveScorersFromServers(servers, 'p_a1', teamA(), teamB());
    // Length matches; value is best-effort (the helper picks 'A' as a
    // sentinel rather than crashing).
    expect(scorers).toHaveLength(1);
  });

  it('returns the same length as the service log', () => {
    const servers = ['p_a1', 'p_b1', 'p_b1', 'p_a1', 'p_a1', 'p_a2'];
    const scorers = deriveScorersFromServers(servers, 'p_b1', teamA(), teamB());
    expect(scorers).toHaveLength(servers.length);
  });
});

describe('undoLastRally', () => {
  it('returns null for an empty game (nothing to undo)', () => {
    const game = { scoreA: 0, scoreB: 0, servers: [], scorers: [] as ('A' | 'B')[] };
    expect(undoLastRally(game, 'p_a1', teamA(), teamB())).toBeNull();
  });

  // The exact sequence from the bug report. This test fails on the old
  // `scoreA >= scoreB` heuristic and passes after the fix.
  it('REGRESSION: A scores 4, B scores 1 (A=4 B=1), undo decrements B not A', () => {
    // The recorded scorers[] is what addPoint writes — we test the
    // happy path (post-fix) here. The legacy-fallback path is covered
    // separately below.
    const game = {
      scoreA: 4,
      scoreB: 1,
      servers: ['p_a1', 'p_a1', 'p_a1', 'p_a1', 'p_a1'],
      scorers: ['A', 'A', 'A', 'A', 'B'] as ('A' | 'B')[],
    };
    // Post-rally next server is on B (singles rule: rally winner serves
    // next), so currentServerId reflects the post-flip state.
    const r = undoLastRally(game, 'p_b1', teamA(), teamB());
    expect(r).not.toBeNull();
    expect(r!.game.scoreA).toBe(4);
    expect(r!.game.scoreB).toBe(0);
    expect(r!.scoredSide).toBe('B');
    // Service should restore to whoever served the rally we just undid.
    expect(r!.restoredServerId).toBe('p_a1');
    expect(r!.game.servers).toHaveLength(4);
    expect(r!.game.scorers).toHaveLength(4);
  });

  it('REGRESSION: undo a second time decrements A and keeps shuttle on A', () => {
    // Continuation of the sequence above: state is now A=4, B=0,
    // scorers ['A','A','A','A'], current server p_a1 (A retained
    // service through rally 3).
    const game = {
      scoreA: 4,
      scoreB: 0,
      servers: ['p_a1', 'p_a1', 'p_a1', 'p_a1'],
      scorers: ['A', 'A', 'A', 'A'] as ('A' | 'B')[],
    };
    const r = undoLastRally(game, 'p_a1', teamA(), teamB());
    expect(r).not.toBeNull();
    expect(r!.game.scoreA).toBe(3);
    expect(r!.game.scoreB).toBe(0);
    expect(r!.restoredServerId).toBe('p_a1');
  });

  // ---- legacy-fallback path: no scorers[] recorded, derive from servers ----

  it('LEGACY FALLBACK: A=4 B=1 with only servers[] still decrements B not A', () => {
    // This is what a pre-fix saved match looks like on disk: servers
    // populated, scorers absent. undoLastRally must derive the right
    // scorer from the service log + post-rally next server.
    const game = {
      scoreA: 4,
      scoreB: 1,
      servers: ['p_a1', 'p_a1', 'p_a1', 'p_a1', 'p_a1'],
      // no scorers field
    };
    const r = undoLastRally(game, 'p_b1', teamA(), teamB());
    expect(r).not.toBeNull();
    expect(r!.game.scoreA).toBe(4);
    expect(r!.game.scoreB).toBe(0);
    expect(r!.scoredSide).toBe('B');
  });

  it('doubles: a service-flipping rally + undo correctly reverses score AND service', () => {
    // Doubles rally where service flipped to the partner of the other
    // team. Pre-rally server p_a1; rally won by B → next server picked
    // by parity on B's new score (1, odd → playerIds[1] = p_b2).
    const teamAd = teamA();
    const teamBd = teamB();
    const newScores = { a: 0, b: 1 };
    const expectedNextServer = nextServerFor('doubles', 'p_a1', 'B', newScores, teamAd, teamBd);
    expect(expectedNextServer).toBe('p_b2');

    const game = {
      scoreA: 0,
      scoreB: 1,
      servers: ['p_a1'],
      scorers: ['B'] as ('A' | 'B')[],
    };
    const r = undoLastRally(game, expectedNextServer, teamAd, teamBd);
    expect(r).not.toBeNull();
    // Score reverses.
    expect(r!.game.scoreB).toBe(0);
    // Service restores to the pre-rally server, NOT the post-flip server.
    expect(r!.restoredServerId).toBe('p_a1');
    expect(r!.game.servers).toEqual([]);
    expect(r!.game.scorers).toEqual([]);
  });

  it('legacy game with neither scorers nor servers falls back to score-based heuristic', () => {
    // Very old data: no service tracking at all. We can't do better than
    // "decrement the higher score" — but new matches (post-this-fix)
    // never hit this path.
    const game = { scoreA: 4, scoreB: 1 };
    const r = undoLastRally(game, null, teamA(), teamB());
    expect(r).not.toBeNull();
    expect(r!.game.scoreA).toBe(3); // legacy heuristic
    expect(r!.game.scoreB).toBe(1);
  });
});
