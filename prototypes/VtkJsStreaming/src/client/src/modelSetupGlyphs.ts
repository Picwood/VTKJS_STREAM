import type { HostDirectionalGlyph } from './protocol';

export interface BackendModelGlyph {
  name: string;
  category: string;
  kind: HostDirectionalGlyph['kind'];
  points: number[][];
  directions: number[][];
  rgba: number[];
  symbolSize: number;
  invert?: boolean;
}

/**
 * Converts backend FE setup glyph descriptors (loads, BCs, gravity, contact pairs)
 * into vtk.js directional glyph primitives for display in `1. Model`.
 */
export function toHostSetupGlyphs(items: readonly BackendModelGlyph[]): HostDirectionalGlyph[] {
  const out: HostDirectionalGlyph[] = [];
  for (const item of items) {
    if (!item.points.length || item.points.length !== item.directions.length) continue;
    const pts = item.points
      .filter(p => p.length === 3 && p.every(v => Number.isFinite(v)))
      .map(p => [p[0]!, p[1]!, p[2]!] as const);
    const dirs = item.directions
      .filter(d => d.length === 3 && d.every(v => Number.isFinite(v)))
      .map(d => [d[0]!, d[1]!, d[2]!] as const);
    if (pts.length === 0 || pts.length !== dirs.length) continue;
    const rgba: readonly [number, number, number, number] = [
      item.rgba[0] ?? 36,
      item.rgba[1] ?? 85,
      item.rgba[2] ?? 212,
      item.rgba[3] ?? 255,
    ];
    out.push({
      name: item.name,
      kind: item.kind,
      points: pts,
      directions: dirs,
      rgba,
      symbolSize: Number.isFinite(item.symbolSize) && item.symbolSize > 0 ? item.symbolSize : 1,
      invert: Boolean(item.invert),
      relativeSize: 1,
    });
  }
  return out;
}
