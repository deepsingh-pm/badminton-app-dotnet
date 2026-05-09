import { useEffect, useState } from 'react';
import { countryName, flagURL } from '../lib/countries';

// Render a country flag from the shared asset drive (same files Wasp3D
// scenes bind to). Source order:
//   1. /api/asset/flag/{Country Name}.png — the local server proxy that
//      reads from <Persistence.Assets.Flags.Wasp3dPath>/{name}.png with
//      a fallback to the local cache directory.
//   2. flagcdn.com — the CDN URL we used pre-shared-drive. Kept as a
//      last-resort fallback so dev setups without the shared drive (or
//      a country file the operator hasn't dropped yet) still render
//      something instead of a broken-image icon.
//
// `code` (ISO-2) drives the CDN URL; `countryName(code)` drives the
// local-asset filename (matches the Persistence.Assets.Flags default
// FilenameKey="name"). Encoded for the URL since names like
// "Türkiye" contain non-ASCII.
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
  const cn = code ? countryName(code) : '';
  const localUrl = cn ? `/api/asset/flag/${encodeURIComponent(cn)}.png` : '';
  const cdnUrl = code ? flagURL(code, 80) : '';
  const [src, setSrc] = useState(localUrl || cdnUrl);
  // Reset the source when the code changes so we re-try the local
  // server before falling through to the CDN again.
  useEffect(() => {
    setSrc(localUrl || cdnUrl);
  }, [localUrl, cdnUrl]);
  if (!code) return null;

  return (
    <img
      src={src}
      onError={() => {
        // First failure: fall through to the CDN. Second failure: keep
        // the broken src — onError only fires per-attempt and the CDN
        // is the last resort.
        if (src !== cdnUrl && cdnUrl) setSrc(cdnUrl);
      }}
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
