import { Camera, Globe, X } from 'lucide-react';
import { useEffect, useRef, type ChangeEvent, type MouseEvent } from 'react';
import { photoAssetUrl } from '../api';
import { COUNTRIES_SORTED, countryCode } from '../lib/countries';
import { compressImageFile } from '../lib/image';
import type { Player } from '../types';
import { Avatar } from './Avatar';
import { Flag } from './Flag';

export interface PlayerFormValue {
  // Optional player id. Set when the form is editing an existing roster
  // record (so the preview Avatar can load the saved photo from
  // /api/asset/photo/{id}.jpg). Left unset for fresh-name entries —
  // the parent form mints an id on submit.
  id?: string;
  name: string;
  country: string;
  // Transient photo channel. During the brief window between picking a
  // file and submitting the form, this holds a "data:image/jpeg;base64,..."
  // preview URL. Form submit detects the data: prefix, uploads the bytes
  // to /api/asset/photo/{id}, and clears the field — by the time the
  // player record is persisted, photo is "" and the file lives on the
  // shared drive.
  photo: string;
}

export type PlayerFormUpdate = Partial<PlayerFormValue>;

// One row capturing a single player's name + country + photo. Used in both
// the full-tournament setup and the quick-match setup. When the typed name
// matches an existing roster entry, country/photo auto-fill from it.
//
// Country dropdown options are explicitly styled (bg-surface-2 text-ink) via
// `select option { ... }` in index.css to fix the Chromium-on-Windows bug
// where non-hovered options render with the OS default colors and disappear.
export function PlayerInputBlock({
  value,
  onChange,
  placeholder,
  roster,
}: {
  value: PlayerFormValue;
  onChange: (update: PlayerFormUpdate) => void;
  placeholder?: string;
  roster: Record<string, Player>;
}) {
  const fileRef = useRef<HTMLInputElement | null>(null);
  const name = value?.name || '';
  const country = value?.country || '';
  const photo = value?.photo || '';
  const id = value?.id || '';

  useEffect(() => {
    const trimmed = name.trim();
    if (!trimmed) return;
    const existing = Object.values(roster || {}).find(
      (p) => p.name && p.name.toLowerCase() === trimmed.toLowerCase(),
    );
    if (!existing) return;
    const updates: PlayerFormUpdate = {};
    const existingCode = countryCode(existing.country);
    if (!country && existingCode) updates.country = existingCode;
    // Adopt the existing player's id so the Avatar preview loads their
    // saved photo from the shared drive. We do NOT copy `existing.photo`
    // — post-migration that field is always empty; the file lives on
    // disk and the asset URL serves it.
    if (!id && existing.id) updates.id = existing.id;
    if (Object.keys(updates).length) onChange(updates);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [name, roster]);

  // Avatar source order: a transient data: URL the operator just picked
  // wins (so the picker preview is instant); otherwise a saved player's
  // shared-drive photo via the asset endpoint; otherwise fall through to
  // the initials placeholder rendered inside Avatar.
  const previewSrc = photo || (id ? photoAssetUrl(id) : '');

  const onPickPhoto = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    const data = await compressImageFile(file);
    if (data) onChange({ photo: data });
    e.target.value = '';
  };

  const clearPhoto = (e: MouseEvent<HTMLButtonElement>) => {
    e.preventDefault();
    e.stopPropagation();
    onChange({ photo: '' });
  };

  return (
    <div className="flex items-center gap-2 md:gap-3 flex-wrap sm:flex-nowrap">
      <div className="relative shrink-0">
        <button
          type="button"
          onClick={() => fileRef.current?.click()}
          className="relative block group"
          title={(photo ? 'Change photo' : 'Add photo') + ' — saved to the shared drive when you create the match. Other devices see it automatically.'}
          aria-label="Upload photo"
        >
          <Avatar src={previewSrc} name={name} size={44} />
          <span className="absolute -bottom-0.5 -right-0.5 bg-court text-ink rounded-full p-1 border-2 border-ink group-hover:bg-live">
            <Camera className="w-2.5 h-2.5" />
          </span>
        </button>
        {photo && (
          <button
            type="button"
            onClick={clearPhoto}
            className="absolute -top-1 -right-1 bg-live text-ink rounded-full p-0.5 border border-ink hover:scale-110 transition-transform"
            title="Remove photo"
            aria-label="Remove photo"
          >
            <X className="w-2.5 h-2.5" strokeWidth={3} />
          </button>
        )}
      </div>
      <input ref={fileRef} type="file" accept="image/*" className="hidden" onChange={onPickPhoto} />
      <input
        value={name}
        onChange={(e) => onChange({ name: e.target.value })}
        placeholder={placeholder || 'Player name'}
        maxLength={40}
        list="player-roster"
        autoComplete="off"
        className="flex-1 min-w-0 bg-transparent border-b border-ink/40 pb-1 font-display text-base md:text-lg focus:outline-none focus:border-accent"
      />
      <div className="flex items-center gap-1.5 shrink-0">
        {country ? <Flag code={country} size={22} /> : <Globe className="w-5 h-5 opacity-25" />}
        <select
          value={country}
          onChange={(e) => onChange({ country: e.target.value })}
          className="bg-transparent border-b border-ink/40 pb-1 font-mono text-[11px] uppercase tracking-widest focus:outline-none focus:border-accent max-w-[120px]"
          title="Country"
        >
          <option value="">— Country —</option>
          {COUNTRIES_SORTED.map((c) => (
            <option key={c.code} value={c.code}>
              {c.code} · {c.name}
            </option>
          ))}
        </select>
      </div>
    </div>
  );
}
