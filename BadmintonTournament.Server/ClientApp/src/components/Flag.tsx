import { countryName, flagURL } from '../lib/countries';

// flagcdn.com sprite. Same CDN-backed approach as the Node version — flags
// look identical across platforms (Windows has no native flag emoji).
export function Flag({
  code,
  size = 18,
  className = '',
  title,
}: {
  code: string | null | undefined;
  size?: number;
  className?: string;
  title?: string;
}) {
  if (!code) return null;
  const cn = countryName(code);
  return (
    <img
      src={flagURL(code, 80)}
      alt={cn}
      title={title || cn}
      width={size}
      height={Math.round(size * 0.75)}
      className={`inline-block align-middle border border-ink/15 shrink-0 ${className}`}
      style={{ objectFit: 'cover' }}
      loading="lazy"
    />
  );
}
