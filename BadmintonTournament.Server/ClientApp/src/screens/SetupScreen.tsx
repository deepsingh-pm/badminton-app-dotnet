import { ChevronLeft, Trophy } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Field } from '../components/Field';
import { PlayerInputBlock } from '../components/PlayerInputBlock';
import { RulesPicker } from '../components/RulesPicker';
import { countryCode, expandCountryClient } from '../lib/countries';
import {
  buildRoundRobin,
  DEFAULT_RULES,
  FORMATS,
  ROUND_LABELS,
} from '../lib/scoring';
import {
  loadDefaults,
  loadPlayers,
  savePlayer,
  saveTournament,
} from '../lib/storage';
import { groupLetter, uid } from '../lib/uid';
import type { Player, Rules } from '../types';
import type { WorkingMatch, WorkingTeam, WorkingTournament } from '../lib/pack';

interface TeamForm {
  id: string;
  p1: string;
  p1Country: string;
  p1Photo: string;
  p2: string;
  p2Country: string;
  p2Photo: string;
}

const blankTeam = (): TeamForm => ({
  id: uid(),
  p1: '', p1Country: '', p1Photo: '',
  p2: '', p2Country: '', p2Photo: '',
});

export function SetupScreen({
  onCancel,
  onCreated,
}: {
  onCancel: () => void;
  onCreated: (t: WorkingTournament) => void;
}) {
  const [name, setName] = useState('');
  const [format, setFormat] = useState<'singles' | 'doubles'>('singles');
  const [teamCount, setTeamCount] = useState(8);
  const [teams, setTeams] = useState<TeamForm[]>(() => Array.from({ length: 8 }, blankTeam));
  const [roster, setRoster] = useState<Record<string, Player>>({});
  const [rules, setRules] = useState<Rules>({ ...DEFAULT_RULES });

  useEffect(() => { loadPlayers().then(setRoster); }, []);
  useEffect(() => { loadDefaults().then(setRules); }, []);

  const fmt = FORMATS[teamCount];

  const updateTeamCount = (n: number) => {
    setTeamCount(n);
    setTeams((prev) => {
      const next = [...prev];
      while (next.length < n) next.push(blankTeam());
      return next.slice(0, n);
    });
  };

  const setPlayer = (i: number, which: 'p1' | 'p2', updates: { name?: string; country?: string; photo?: string }) => {
    setTeams((prev) =>
      prev.map((t, idx) => {
        if (idx !== i) return t;
        const out: TeamForm = { ...t };
        if (updates.name !== undefined) out[which] = updates.name;
        if (updates.country !== undefined) out[`${which}Country` as 'p1Country' | 'p2Country'] = updates.country;
        if (updates.photo !== undefined) out[`${which}Photo` as 'p1Photo' | 'p2Photo'] = updates.photo;
        return out;
      }),
    );
  };

  const validate = (): string | null => {
    if (!name.trim()) return 'Give your tournament a name.';
    for (let i = 0; i < teamCount; i++) {
      if (!teams[i].p1.trim()) return `Player ${i + 1} (Team ${i + 1}) name is required.`;
      if (format === 'doubles' && !teams[i].p2.trim()) return `Doubles partner for Team ${i + 1} is required.`;
    }
    return null;
  };

  const create = async () => {
    const err = validate();
    if (err) {
      alert(err);
      return;
    }

    // Resolve player names to IDs (existing roster or create new). Country
    // and photo only attach to *new* players — to change an existing
    // player's flag/photo, edit them via the roster (or save them again).
    const byName = new Map<string, Player>();
    Object.values(roster).forEach((p) => byName.set(p.name.toLowerCase(), p));
    const newPlayers: Player[] = [];
    const updatedPlayers: Player[] = [];

    const resolve = (rawName: string, country: string, photo: string): Player => {
      const trimmed = rawName.trim();
      const existing = byName.get(trimmed.toLowerCase());
      if (existing) {
        const patch: Partial<Player> = {};
        if (country && country !== countryCode(existing.country)) patch.country = expandCountryClient(country);
        if (photo && photo !== existing.photo) patch.photo = photo;
        if (Object.keys(patch).length) {
          const merged: Player = { ...existing, ...patch };
          updatedPlayers.push(merged);
          byName.set(trimmed.toLowerCase(), merged);
          return merged;
        }
        return existing;
      }
      const id = `p_${uid()}`;
      const created: Player = {
        id,
        name: trimmed,
        country: expandCountryClient(country),
        photo: photo || '',
        createdAt: new Date().toISOString(),
      };
      newPlayers.push(created);
      byName.set(trimmed.toLowerCase(), created);
      return created;
    };

    const tournamentId = `trn_${uid()}`;
    const now = Date.now();

    const teamObjs: WorkingTeam[] = teams.slice(0, teamCount).map((t, i) => {
      const p1 = resolve(t.p1, t.p1Country, t.p1Photo);
      const p2 = format === 'doubles' ? resolve(t.p2, t.p2Country, t.p2Photo) : null;
      return {
        id: `tm_${uid()}`,
        seed: i + 1,
        playerIds: p2 ? [p1.id, p2.id] : [p1.id],
        players: p2 ? [p1.name, p2.name] : [p1.name],
        label: format === 'singles' ? p1.name : `${p1.name} / ${p2!.name}`,
      };
    });

    // Snake-seed teams into groups.
    const groupSlots: string[][] = Array.from({ length: fmt.groups }, () => []);
    teamObjs.forEach((t, i) => {
      const round = Math.floor(i / fmt.groups);
      const idx = round % 2 === 0 ? i % fmt.groups : fmt.groups - 1 - (i % fmt.groups);
      groupSlots[idx].push(t.id);
    });

    const matches: Record<string, WorkingMatch> = {};
    const groups = groupSlots.map((teamIds, gi) => {
      const pairs = buildRoundRobin(teamIds);
      const matchIds = pairs.map((p) => {
        const id = `m_${uid()}`;
        matches[id] = {
          id,
          teamA: p.teamA,
          teamB: p.teamB,
          games: [{ scoreA: 0, scoreB: 0, servers: [] }],
          stage: 'group',
          groupId: `g_${gi}_${tournamentId}`,
          servingPlayerId: null,
        };
        return id;
      });
      return { id: `g_${gi}_${tournamentId}`, name: `Group ${groupLetter(gi)}`, teamIds, matchIds };
    });

    const tournament: WorkingTournament = {
      id: tournamentId,
      name: name.trim(),
      type: 'tournament',
      format,
      teamCount,
      status: 'group',
      rules,
      championId: null,
      teams: teamObjs,
      groups,
      matches,
      bracket: { rounds: fmt.bracket, matchesByRound: {} },
      formatConfig: fmt,
      createdAt: now,
      updatedAt: now,
    };

    await saveTournament(tournament, newPlayers);
    await Promise.all(updatedPlayers.map((p) => savePlayer(p)));
    onCreated(tournament);
  };

  return (
    <div className="max-w-3xl mx-auto px-6 md:px-10 py-8 md:py-12">
      <button
        onClick={onCancel}
        className="flex items-center gap-1.5 font-mono text-xs uppercase tracking-widest mb-8 hover:text-live"
      >
        <ChevronLeft className="w-4 h-4" /> Back
      </button>

      <h1 className="font-display text-5xl md:text-7xl font-black leading-[0.9] mb-2">
        New<br />
        <span className="text-accent">Tournament</span>
      </h1>
      <p className="font-body italic text-ink-muted text-lg mb-10">
        Set the scene. Cast your players. Begin.
      </p>

      <div className="space-y-8">
        <Field label="Tournament Name" hint="What shall we call this?">
          <input
            type="text"
            value={name}
            onChange={(e) => setName(e.target.value)}
            placeholder="e.g. Sunday Smash 2026"
            maxLength={40}
            className="w-full bg-transparent border-b-2 border-ink py-2 font-display text-2xl md:text-3xl placeholder:text-ink/25 focus:outline-none focus:border-accent"
          />
        </Field>

        <Field label="Format" hint="Singles or doubles">
          <div className="flex gap-2 md:gap-3">
            {[
              { v: 'singles' as const, label: 'Singles', sub: '1 v 1' },
              { v: 'doubles' as const, label: 'Doubles', sub: '2 v 2' },
            ].map((opt) => (
              <button
                key={opt.v}
                onClick={() => setFormat(opt.v)}
                className={`flex-1 border-2 border-ink py-4 md:py-5 transition-colors ${
                  format === opt.v ? 'bg-court text-ink' : 'hover:bg-ink/5'
                }`}
              >
                <div className="font-display text-xl md:text-2xl font-semibold">{opt.label}</div>
                <div className="font-mono text-[10px] uppercase tracking-widest opacity-70 mt-0.5">{opt.sub}</div>
              </button>
            ))}
          </div>
        </Field>

        <RulesPicker value={rules} onChange={setRules} />

        <Field
          label={format === 'doubles' ? 'Number of Pairs' : 'Number of Players'}
          hint={`${fmt.groups} group${fmt.groups > 1 ? 's' : ''} of ${fmt.perGroup}, top ${fmt.advance} advance`}
        >
          <div className="grid grid-cols-5 gap-2">
            {[4, 6, 8, 12, 16].map((n) => (
              <button
                key={n}
                onClick={() => updateTeamCount(n)}
                className={`border-2 border-ink py-3 font-mono text-lg md:text-xl font-bold transition-colors ${
                  teamCount === n ? 'bg-accent text-bg' : 'hover:bg-ink/5'
                }`}
              >
                {n}
              </button>
            ))}
          </div>
          <div className="mt-3 font-mono text-[10px] uppercase tracking-widest text-ink-muted">
            Bracket: {fmt.bracket.map((r) => ROUND_LABELS[r]).join(' → ')}
          </div>
        </Field>

        <Field label={format === 'doubles' ? 'Pairs' : 'Players'} hint="The cast — name, nation, photo">
          <ul className="space-y-3">
            {teams.slice(0, teamCount).map((t, i) => (
              <li key={t.id} className="border-2 border-ink bg-surface p-3 md:p-4">
                <div className="flex items-center gap-3 mb-3">
                  <div className="font-mono text-[10px] uppercase tracking-[0.25em] font-bold bg-court text-ink px-2 py-1">
                    Team {String(i + 1).padStart(2, '0')}
                  </div>
                  <div className="flex-1 h-[2px] bg-ink/15" />
                  <div className="font-mono text-[9px] uppercase tracking-widest text-ink-muted">Seed {i + 1}</div>
                </div>
                <div className="space-y-3">
                  <PlayerInputBlock
                    value={{ name: t.p1, country: t.p1Country, photo: t.p1Photo }}
                    onChange={(u) => setPlayer(i, 'p1', u)}
                    placeholder={format === 'doubles' ? 'Player 1' : 'Player name'}
                    roster={roster}
                  />
                  {format === 'doubles' && (
                    <PlayerInputBlock
                      value={{ name: t.p2, country: t.p2Country, photo: t.p2Photo }}
                      onChange={(u) => setPlayer(i, 'p2', u)}
                      placeholder="Player 2"
                      roster={roster}
                    />
                  )}
                </div>
              </li>
            ))}
          </ul>
          {Object.keys(roster).length > 0 && (
            <p className="mt-2 font-mono text-[10px] uppercase tracking-widest text-ink-muted">
              {Object.keys(roster).length} player{Object.keys(roster).length === 1 ? '' : 's'} in roster — start
              typing to autocomplete
            </p>
          )}
          <datalist id="player-roster">
            {Object.values(roster).map((p) => (
              <option key={p.id} value={p.name} />
            ))}
          </datalist>
        </Field>

        <button
          onClick={create}
          className="w-full bg-court text-ink hover:bg-accent hover:text-bg transition-colors py-5 md:py-6 font-mono text-sm md:text-base font-bold uppercase tracking-[0.25em] flex items-center justify-center gap-3"
        >
          <Trophy className="w-5 h-5" /> Begin Tournament
        </button>
      </div>
    </div>
  );
}
