// Street maps on Web Mercator tiles (OpenStreetMap and compatible servers): the same math as Maps.cs.
// Fit the markers into the box, list the tiles that cover it, place the markers.
import type { MapSpec } from '../model/types';
import { getPath, renderTemplate, type EvalContext, type Row } from './expressions';

export const DEFAULT_TILE_URL = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
export const DEFAULT_ATTRIBUTION = '© OpenStreetMap contributors';
const TILE = 256;
const MAX_LAT = 85.05112878;
const NO_FORMAT = { kind: 'none', decimals: 0, currency: '' } as const;

export interface MapPoint {
  lat: number;
  lng: number;
  label: string;
}
/** One 256-px tile at its position inside the map box (may stick out: clip to the box). */
export interface MapTile {
  url: string;
  left: number;
  top: number;
  size: number;
}
export interface MapMarker {
  x: number;
  y: number;
  label: string;
}
export interface MapLayout {
  zoom: number;
  tiles: MapTile[];
  markers: MapMarker[];
}

export function defaultMapSpec(): MapSpec {
  return { latField: '', lngField: '', label: '', markerColor: '#e34948', markerSize: 12, tileUrl: DEFAULT_TILE_URL, attribution: DEFAULT_ATTRIBUTION, zoom: 0, maxZoom: 15 };
}

const num = (v: unknown): number | null => {
  if (v == null || v === '') return null;
  const n = typeof v === 'number' ? v : Number(String(v).trim());
  return Number.isFinite(n) ? n : null;
};

/** The markers of `rows`: rows without a valid latitude/longitude are skipped. */
export function mapPoints(spec: MapSpec, rows: Row[], ctx: EvalContext): MapPoint[] {
  const out: MapPoint[] = [];
  if (!spec.latField || !spec.lngField) return out;
  for (const row of rows) {
    const lat = num(getPath(row, spec.latField));
    const lng = num(getPath(row, spec.lngField));
    if (lat == null || lng == null || Math.abs(lat) > 90 || Math.abs(lng) > 180) continue;
    const label = spec.label?.trim() ? renderTemplate(spec.label, { ...ctx, row }, NO_FORMAT) : '';
    out.push({ lat, lng, label });
  }
  return out;
}

/** World position in 0..1 (x east, y south). */
export function project(lat: number, lng: number): { x: number; y: number } {
  const phi = (Math.max(-MAX_LAT, Math.min(MAX_LAT, lat)) * Math.PI) / 180;
  return { x: (lng + 180) / 360, y: 0.5 - Math.log(Math.tan(Math.PI / 4 + phi / 2)) / (2 * Math.PI) };
}

/** Zoom, tiles and marker positions for a w × h box. */
export function layoutMap(spec: MapSpec, points: MapPoint[], w: number, h: number): MapLayout {
  const pad = Math.max(8, spec.markerSize) + 6;
  let zoom: number;
  let cx = 0.5;
  let cy = 0.5;
  if (!points.length) zoom = spec.zoom > 0 ? spec.zoom : 1;
  else {
    let [minX, maxX, minY, maxY] = [Infinity, -Infinity, Infinity, -Infinity];
    for (const p of points) {
      const { x, y } = project(p.lat, p.lng); // a loop, not Math.min(...): a map may hold 20,000 markers
      if (x < minX) minX = x;
      if (x > maxX) maxX = x;
      if (y < minY) minY = y;
      if (y > maxY) maxY = y;
    }
    cx = (minX + maxX) / 2;
    cy = (minY + maxY) / 2;
    if (spec.zoom > 0) zoom = spec.zoom;
    else {
      // the closest zoom at which every marker fits inside the padded box
      const maxZ = Math.max(1, Math.min(19, spec.maxZoom || 15));
      zoom = 0;
      for (let z = maxZ; z >= 0; z--) {
        const world = TILE * 2 ** z;
        if ((maxX - minX) * world <= Math.max(1, w - 2 * pad) && (maxY - minY) * world <= Math.max(1, h - 2 * pad)) {
          zoom = z;
          break;
        }
      }
    }
  }
  zoom = Math.max(0, Math.min(19, Math.round(zoom)));
  const size = TILE * 2 ** zoom;
  const originX = cx * size - w / 2;
  const originY = cy * size - h / 2;

  const tiles: MapTile[] = [];
  const n = 2 ** zoom;
  const url = spec.tileUrl?.trim() || DEFAULT_TILE_URL;
  for (let ty = Math.floor(originY / TILE); ty * TILE < originY + h; ty++) {
    if (ty < 0 || ty >= n) continue;
    for (let tx = Math.floor(originX / TILE); tx * TILE < originX + w; tx++) {
      const wx = ((tx % n) + n) % n; // the world repeats east-west
      tiles.push({ url: tileUrl(url, zoom, wx, ty), left: tx * TILE - originX, top: ty * TILE - originY, size: TILE });
    }
  }
  const markers = points.map((p) => {
    const { x, y } = project(p.lat, p.lng);
    return { x: x * size - originX, y: y * size - originY, label: p.label };
  });
  return { zoom, tiles, markers };
}

export const tileUrl = (template: string, z: number, x: number, y: number) =>
  template.replace('{z}', String(z)).replace('{x}', String(x)).replace('{y}', String(y)).replace('{s}', 'abc'[(x + y) % 3]);
