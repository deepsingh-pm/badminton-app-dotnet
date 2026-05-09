import { useEffect, useState } from 'react';
import { initialsOf } from '../lib/image';

// Render a player photo or a name-initial placeholder. The `src` prop is
// the canonical image URL — almost always /api/asset/photo/{id}.jpg in
// production paths, occasionally a transient data: URL during the brief
// window between picking a photo in a setup form and the form being
// submitted (the form-submit upload then writes the file and the next
// render uses /api/asset/photo/...).
//
// onError handling: if the image 404s or otherwise fails to load (a
// player with no uploaded photo on the shared drive), we fall back to
// the initials placeholder rather than the browser's default broken-
// image icon. State resets when `src` changes so a stale error from a
// previous player id doesn't suppress a fresh load.
export function Avatar({
  src,
  name,
  size = 36,
  className = '',
}: {
  src?: string | null;
  name?: string | null;
  size?: number;
  className?: string;
}) {
  const px = `${size}px`;
  const [errored, setErrored] = useState(false);
  // Reset the error flag on every src change so retrying a player whose
  // file just got uploaded actually paints.
  useEffect(() => {
    setErrored(false);
  }, [src]);

  if (src && !errored) {
    return (
      <img
        src={src}
        alt={name || 'Player'}
        title={name || ''}
        onError={() => setErrored(true)}
        className={`rounded-full object-cover border border-ink shrink-0 ${className}`}
        style={{ width: px, height: px }}
      />
    );
  }
  return (
    <div
      className={`rounded-full border border-ink bg-surface flex items-center justify-center shrink-0 font-mono font-bold uppercase text-ink ${className}`}
      style={{ width: px, height: px, fontSize: `${Math.max(10, Math.round(size * 0.36))}px` }}
      aria-label={name || ''}
      title={name || ''}
    >
      {initialsOf(name)}
    </div>
  );
}
