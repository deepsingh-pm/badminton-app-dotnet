import { ChevronLeft, Zap } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Field } from '../components/Field';
import { PlayerInputBlock } from '../components/PlayerInputBlock';
import { RulesPicker } from '../components/RulesPicker';
import { countryCode, expandCountryClient } from '../lib/countries';
import { DEFAULT_RULES } from '../lib/scoring';
import { loadDefaults, loadPlayers, savePlayer, saveTournament } from '../lib/storage';
import { uid } from '../lib/uid';
import type { Player, Rules } from '../types';
import type { WorkingTournament } from '../lib/pack';

interface SideForm {
  p1: string;
  p1Country: string;
  p1Photo: string;
  p2: string;
  p2Country: string;
  p2Photo: string;
}

const blankSide = (): SideForm => ({
  p1: '', p1Country: '', p1Photo: '',
  p2: '', p2Country: '', p2Photo: '',
});

export function DayMatchSetupScreen({
  onCancel,
  onCreated,
}: {
  onCancel: () => void;
  onCreated: (t: WorkingTournament, matchId: string) => void;
}) {
  const [name, setName] = useState('');
  const [format, setFormat] = useState<'singles' | 'doubles'>('singles');
  const [teamA, setTeamA] = useState<SideForm>(blankSide);
  const [teamB, setTeamB] = useState<SideForm>(blankSide);
  const [roster, setRoster] = useState<Record<string, Player>>({});
  const [rules, setRules] = useState<Rules>({ ...DEFAULT_RULES });

  useEffect(() => { loadPlayers().then(setRoster); }, []);
  useEffect(() => { loadDefaults().then(setRules); }, []);

  const validate = (): string | null => {
    if (!teamA.p1.trim()) return 'Side A needs a player.';
    if (!teamB.p1.trim()) return 'Side B needs a player.';
    if (format === 'doubles' && (!teamA.p2.trim() || !teamB.p2.trim())) return 'Doubles needs two players per side.';
    return null;
  };

  const create = async () => {
    const err = validate();
    if (err) {
      alert(err);
      return;
    }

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

    const a1 = resolve(teamA.p1, teamA.p1Country, teamA.p1Photo);
    const a2 = format === 'doubles' ? resolve(teamA.p2, teamA.p2Country, teamA.p2Photo) : null;
    const b1 = resolve(teamB.p1, teamB.p1Country, teamB.p1Photo);
    const b2 = format === 'doubles' ? resolve(teamB.p2, teamB.p2Country, teamB.p2Photo) : null;

    const aLabel = format === 'singles' ? a1.name : `${a1.name} / ${a2!.name}`;
    const bLabel = format === 'singles' ? b1.name : `${b1.name} / ${b2!.name}`;

    const teams = [
      {
        id: `tm_${uid()}`,
        seed: 1,
        label: aLabel,
        playerIds: a2 ? [a1.id, a2.id] : [a1.id],
        players: a2 ? [a1.name, a2.name] : [a1.name],
      },
      {
        id: `tm_${uid()}`,
        seed: 2,
        label: bLabel,
        playerIds: b2 ? [b1.id, b2.id] : [b1.id],
        players: b2 ? [b1.name, b2.name] : [b1.name],
      },
    ];

    const matchId = `m_${uid()}`;
    const groupId = `g_dm_${tournamentId}`;
    const matches = {
      [matchId]: {
        id: matchId,
        teamA: teams[0].id,
        teamB: teams[1].id,
        games: [{ scoreA: 0, scoreB: 0, servers: [] }],
        // Packed inside the synthetic group below; the server precomputes the
        // dayMatch shape from the parent tournament type.
        stage: 'group' as const,
        groupId,
        servingPlayerId: null,
      },
    };
    const finalName = name.trim() || `${aLabel} vs ${bLabel}`;
    const tournament: WorkingTournament = {
      id: tournamentId,
      name: finalName,
      type: 'dayMatch',
      format,
      teamCount: 2,
      status: 'live',
      rules,
      championId: null,
      teams,
      matches,
      groups: [{ id: groupId, name: 'Match', teamIds: [teams[0].id, teams[1].id], matchIds: [matchId] }],
      bracket: { rounds: [], matchesByRound: {} },
      formatConfig: null,
      createdAt: now,
      updatedAt: now,
    };

    await saveTournament(tournament, newPlayers);
    await Promise.all(updatedPlayers.map((p) => savePlayer(p)));
    onCreated(tournament, matchId);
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
        Quick<br />
        <span className="text-accent">Match</span>
      </h1>
      <p className="font-body italic text-ink-muted text-lg mb-10">
        Two sides. One scoreboard. Begin in seconds.
      </p>

      <div className="space-y-8">
        <Field label="Match Name" hint="Optional — leave blank to auto-name">
          <input
            type="text"
            value={name}
            onChange={(e) => setName(e.target.value)}
            placeholder="e.g. Court 3 · Tuesday"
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

        <div className="grid md:grid-cols-2 gap-4 md:gap-6">
          <SideInput label="Side A" team={teamA} setTeam={setTeamA} format={format} accent="var(--ink)" roster={roster} />
          <SideInput label="Side B" team={teamB} setTeam={setTeamB} format={format} accent="var(--live)" roster={roster} />
        </div>
        {Object.keys(roster).length > 0 && (
          <p className="font-mono text-[10px] uppercase tracking-widest text-ink-muted -mt-4">
            {Object.keys(roster).length} player{Object.keys(roster).length === 1 ? '' : 's'} in roster — start typing
            to autocomplete
          </p>
        )}
        <datalist id="player-roster">
          {Object.values(roster).map((p) => (
            <option key={p.id} value={p.name} />
          ))}
        </datalist>

        <button
          onClick={create}
          className="w-full bg-court text-ink hover:bg-accent hover:text-bg transition-colors py-5 md:py-6 font-mono text-sm md:text-base font-bold uppercase tracking-[0.25em] flex items-center justify-center gap-3"
        >
          <Zap className="w-5 h-5" /> Start Scoring
        </button>
      </div>
    </div>
  );
}

function SideInput({
  label,
  team,
  setTeam,
  format,
  accent,
  roster,
}: {
  label: string;
  team: SideForm;
  setTeam: (t: SideForm) => void;
  format: 'singles' | 'doubles';
  accent: string;
  roster: Record<string, Player>;
}) {
  const setP1 = (u: { name?: string; country?: string; photo?: string }) =>
    setTeam({
      ...team,
      p1: u.name !== undefined ? u.name : team.p1,
      p1Country: u.country !== undefined ? u.country : team.p1Country,
      p1Photo: u.photo !== undefined ? u.photo : team.p1Photo,
    });
  const setP2 = (u: { name?: string; country?: string; photo?: string }) =>
    setTeam({
      ...team,
      p2: u.name !== undefined ? u.name : team.p2,
      p2Country: u.country !== undefined ? u.country : team.p2Country,
      p2Photo: u.photo !== undefined ? u.photo : team.p2Photo,
    });
  return (
    <div className="border-2 border-ink bg-surface p-4 md:p-5">
      <div className="flex items-center justify-between mb-4">
        <div className="font-mono text-[10px] uppercase tracking-[0.3em] font-bold">{label}</div>
        <div className="w-3 h-3" style={{ backgroundColor: accent }} />
      </div>
      <div className="space-y-3">
        <PlayerInputBlock
          value={{ name: team.p1, country: team.p1Country, photo: team.p1Photo }}
          onChange={setP1}
          placeholder={format === 'doubles' ? 'Player 1' : 'Player'}
          roster={roster}
        />
        {format === 'doubles' && (
          <PlayerInputBlock
            value={{ name: team.p2, country: team.p2Country, photo: team.p2Photo }}
            onChange={setP2}
            placeholder="Player 2"
            roster={roster}
          />
        )}
      </div>
    </div>
  );
}
