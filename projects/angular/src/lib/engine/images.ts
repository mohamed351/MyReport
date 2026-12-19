// Picture sources, the same rules as the .NET engine (MyReport.Core/Engine/Images.cs). A picture can be:
// a URL; a data: URL; plain base64 with no data: prefix (what ASP.NET writes for byte[] in JSON, or an image column
// sent as text); hex text (0x89504E47…); a byte array ([137,80,78,71,…] or Node's { type: 'Buffer', data: […] }).

import { evaluate, renderTemplate, type EvalContext } from './expressions';

const NO_FORMAT = { kind: 'none', decimals: 0, currency: '' } as const;

/** The image type of some bytes, from their first bytes. */
export function sniffMime(b: ArrayLike<number>): string | null {
  const at = (i: number) => b[i] ?? -1;
  if (at(0) === 0x89 && at(1) === 0x50 && at(2) === 0x4e && at(3) === 0x47) return 'image/png';
  if (at(0) === 0xff && at(1) === 0xd8 && at(2) === 0xff) return 'image/jpeg';
  if (at(0) === 0x47 && at(1) === 0x49 && at(2) === 0x46 && at(3) === 0x38) return 'image/gif';
  if (at(0) === 0x52 && at(1) === 0x49 && at(2) === 0x46 && at(3) === 0x46 && at(8) === 0x57 && at(9) === 0x45 && at(10) === 0x42 && at(11) === 0x50) return 'image/webp';
  if (at(0) === 0x42 && at(1) === 0x4d) return 'image/bmp';
  if (at(0) === 0 && at(1) === 0 && at(2) === 1 && at(3) === 0) return 'image/x-icon';
  let head = '';
  for (let i = 0; i < Math.min(b.length, 256); i++) head += String.fromCharCode(b[i]);
  head = head.replace(/^[\uFEFF\s]+/, '').toLowerCase();
  if (head.startsWith('<svg') || (head.startsWith('<?xml') && head.includes('<svg'))) return 'image/svg+xml';
  return null;
}

function decodeBase64Head(text: string, chars = 64): Uint8Array | null {
  try {
    const s = atob(text.replace(/\s+/g, '').slice(0, Math.floor(chars / 4) * 4));
    return Uint8Array.from(s, (c) => c.charCodeAt(0));
  } catch {
    return null;
  }
}

/** Bytes as a data: URL, typed from their first bytes (an OLE header before the picture, as in Access/Northwind, is skipped). */
export function bytesToDataUrl(bytes: ArrayLike<number>): string {
  let arr = Uint8Array.from(bytes as ArrayLike<number>);
  let mime = sniffMime(arr);
  if (!mime && arr.length > 300) {
    for (let i = 1; i < Math.min(arr.length - 8, 600); i++) {
      const m = sniffMime(arr.subarray(i, i + 300));
      if (m === 'image/png' || m === 'image/jpeg' || m === 'image/gif' || m === 'image/bmp') {
        arr = arr.subarray(i);
        mime = m;
        break;
      }
    }
  }
  let bin = '';
  for (let i = 0; i < arr.length; i += 0x8000) bin += String.fromCharCode(...arr.subarray(i, i + 0x8000));
  return `data:${mime ?? 'application/octet-stream'};base64,${btoa(bin)}`;
}

/** A picture value (from a field, parameter or the report) as something an <img> can show. */
export function toImageSrc(value: unknown): string {
  if (value == null || value === '') return '';
  if (Array.isArray(value) && value.length && value.every((x) => typeof x === 'number')) return bytesToDataUrl(value);
  if (typeof value === 'object') {
    const v = value as { type?: string; data?: unknown };
    if (v.type === 'Buffer' && Array.isArray(v.data)) return bytesToDataUrl(v.data as number[]);
    if (value instanceof Uint8Array || value instanceof ArrayBuffer) return bytesToDataUrl(new Uint8Array(value as ArrayBuffer));
    return '';
  }
  const src = String(value).trim();
  if (!src) return '';
  if (/^data:/i.test(src)) {
    const comma = src.indexOf(',');
    const header = src.slice(0, comma);
    if (comma < 0 || /^data:image\//i.test(header) || !/;base64/i.test(header)) return src;
    const mime = (() => {
      const b = decodeBase64Head(src.slice(comma + 1));
      return b ? sniffMime(b) : null;
    })();
    return mime ? `data:${mime};base64,${src.slice(comma + 1)}` : src;
  }
  if (src.length >= 16 && src.length % 2 === 0 && /^(0x)?[0-9a-f]+$/i.test(src)) {
    const hex = src.replace(/^0x/i, '');
    const bytes = new Uint8Array(hex.length / 2);
    for (let i = 0; i < bytes.length; i++) bytes[i] = parseInt(hex.substr(i * 2, 2), 16);
    if (sniffMime(bytes) || bytes.length > 300) return bytesToDataUrl(bytes);
  }
  if (src.length >= 16 && !/[.:]/.test(src) && /^[A-Za-z0-9+/\r\n]+={0,2}$/.test(src)) {
    const b = decodeBase64Head(src);
    const mime = b && sniffMime(b);
    if (mime) return `data:${mime};base64,${src.replace(/\s+/g, '')}`;
  }
  // A list of byte values as text ("137,80,78,71,…"), e.g. a byte array rendered by a template
  if (/^\d{1,3}(,\d{1,3}){15,}$/.test(src)) {
    const bytes = src.split(',').map(Number);
    if (sniffMime(bytes)) return bytesToDataUrl(bytes);
  }
  return src;
}

/**
 * A picture template evaluated: "logo.png" (static), "{Photo}" (a field: URL, base64 or bytes), "{@Logo}"
 * (a parameter), "https://…/{ProductId}.png".
 */
export function resolveImage(template: string | undefined, ctx: EvalContext): string {
  if (!template?.trim()) return '';
  if (!template.includes('{')) return toImageSrc(template);
  const single = /^\s*\{([^{}]+)\}\s*$/.exec(template);
  if (single) {
    try {
      return toImageSrc(evaluate(single[1], ctx));
    } catch {
      return '';
    }
  }
  return toImageSrc(renderTemplate(template, ctx, NO_FORMAT));
}

/**
 * The box (centred on the page, before rotation) a page background is fitted into, so that once rotated by `angle`
 * degrees it covers the page (fit "cover") or fits inside it (the other fits). 90/270 swap the page's width and
 * height. The .NET engine uses the same rule (Images.BackgroundBox).
 */
export function backgroundBox(pageW: number, pageH: number, angle: number, fit: string): { w: number; h: number } {
  const a = (((angle || 0) % 360) + 360) % 360;
  if (a === 0) return { w: pageW, h: pageH };
  const rad = (a * Math.PI) / 180;
  const c = Math.abs(Math.cos(rad));
  const s = Math.abs(Math.sin(rad));
  if (fit === 'cover') return { w: pageW * c + pageH * s, h: pageW * s + pageH * c };
  const [bw, bh] = s > c ? [pageH, pageW] : [pageW, pageH];
  const k = Math.min(pageW / (bw * c + bh * s), pageH / (bw * s + bh * c));
  return { w: bw * k, h: bh * k };
}

/** CSS object-fit for a background fit. */
export const BG_OBJECT_FIT = { cover: 'cover', contain: 'contain', stretch: 'fill', center: 'none' } as const;
