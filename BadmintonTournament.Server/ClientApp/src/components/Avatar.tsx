import { initialsOf } from '../lib/image';

export function Avatar({
  photo,
  name,
  size = 36,
  className = '',
}: {
  photo?: string | null;
  name?: string | null;
  size?: number;
  className?: string;
}) {
  const px = `${size}px`;
  if (photo) {
    return (
      <img
        src={photo}
        alt={name || 'Player'}
        title={name || ''}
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
