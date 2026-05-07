// Resize to <= maxSize on the longest edge and re-encode as JPEG so we can
// safely embed photos in the master JSON without bloating it. Mirrors the
// Node version's compressImageFile() exactly.

export async function compressImageFile(
  file: File | null | undefined,
  maxSize = 256,
  quality = 0.78,
): Promise<string | null> {
  if (!file || !file.type || !file.type.startsWith('image/')) return null;
  if (file.size > 12 * 1024 * 1024) {
    alert('Image is too large (>12 MB). Please pick a smaller one.');
    return null;
  }
  try {
    const dataUrl = await new Promise<string>((resolve, reject) => {
      const r = new FileReader();
      r.onload = () => resolve(r.result as string);
      r.onerror = reject;
      r.readAsDataURL(file);
    });
    const img = await new Promise<HTMLImageElement>((resolve, reject) => {
      const i = new Image();
      i.onload = () => resolve(i);
      i.onerror = reject;
      i.src = dataUrl;
    });
    const w = img.naturalWidth;
    const h = img.naturalHeight;
    const scale = Math.min(1, maxSize / Math.max(w, h));
    const sw = Math.max(1, Math.round(w * scale));
    const sh = Math.max(1, Math.round(h * scale));
    const canvas = document.createElement('canvas');
    canvas.width = sw;
    canvas.height = sh;
    const ctx = canvas.getContext('2d');
    if (!ctx) return null;
    ctx.fillStyle = '#fff';
    ctx.fillRect(0, 0, sw, sh);
    ctx.drawImage(img, 0, 0, sw, sh);
    return canvas.toDataURL('image/jpeg', quality);
  } catch (e) {
    console.error('compressImageFile', e);
    alert('Could not read that image.');
    return null;
  }
}

export function initialsOf(name: string | null | undefined): string {
  if (!name) return '?';
  const parts = String(name).trim().split(/\s+/).slice(0, 2);
  const ini = parts.map((p) => p[0]?.toUpperCase()).join('');
  return ini || '?';
}
