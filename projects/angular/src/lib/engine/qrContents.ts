import type { QrContent, ReportElement } from '../model/types';

/** What a QR code holds: its text (default), the PDF link (link) or a render server link with the data (data). */
export function qrContentMode(el: ReportElement): QrContent {
  const c = el.qr?.content;
  return c === 'link' || c === 'data' ? c : 'text';
}
