export interface HistorySeriesSummary {
  set: string;
  field: string;
  component: string;
  unit: string;
  entries: string[];
  samples: number;
  minimumTime: number | null;
  maximumTime: number | null;
  isDerived?: boolean;
  xAxisLabel?: string;
  xAxisUnit?: string;
}

export interface HistoryResultCatalog {
  series: HistorySeriesSummary[];
  diagnostics: string[];
}

export interface HistoryResultTable {
  set: string;
  field: string;
  component: string;
  columns: string[];
  rows: Array<Array<number | string | null>>;
  xAxisLabel?: string;
  xAxisUnit?: string;
}

export interface FieldSummaryResponse {
  field: { name: string; component: string; step: number; increment: number; time: number };
  valueCount: number;
  missingCount?: number;
  units: string;
  minimum: number;
  minimumNodeId: number;
  maximum: number;
  maximumNodeId: number;
  mean: number;
  sha256: string;
}

export interface NodeProbeResponse {
  field: { name: string; component: string; step: number; increment: number; time: number };
  nodeId: number;
  value: number;
  units: string;
  x: number;
  y: number;
  z: number;
  scale: number;
  deformedX: number;
  deformedY: number;
  deformedZ: number;
  u1: number | null;
  u2: number | null;
  u3: number | null;
}

const SERIES_PALETTE = ['#2455d4', '#d9483b', '#1f8a68', '#6e4ad6', '#d97706', '#0891b2'];

export function formatMetric(value: number): string {
  if (!Number.isFinite(value)) return '—';
  if (value === 0) return '0';
  const abs = Math.abs(value);
  if (abs >= 1e5 || abs < 1e-3) return value.toExponential(4);
  return Number(value.toPrecision(6)).toString();
}

export function renderHistoryChart(container: HTMLElement, table: HistoryResultTable, unit: string): void {
  container.replaceChildren();
  const seriesCount = Math.max(0, table.columns.length - 1);
  if (!table.rows.length || seriesCount === 0) {
    const empty = document.createElement('p');
    empty.className = 'muted';
    empty.textContent = 'No numeric samples available in this series.';
    container.append(empty);
    return;
  }

  const pointsBySeries: Array<Array<[number, number]>> = Array.from({ length: seriesCount }, () => []);
  const allX: number[] = [];
  const allY: number[] = [];
  for (const row of table.rows) {
    const t = Number(row[0]);
    if (!Number.isFinite(t)) continue;
    allX.push(t);
    for (let c = 0; c < seriesCount; c++) {
      const raw = row[c + 1];
      if (raw === null || raw === undefined || raw === '') continue;
      const y = Number(raw);
      if (Number.isFinite(y)) {
        pointsBySeries[c]!.push([t, y]);
        allY.push(y);
      }
    }
  }
  if (!allX.length || !allY.length) {
    const empty = document.createElement('p');
    empty.className = 'muted';
    empty.textContent = 'No finite samples to plot.';
    container.append(empty);
    return;
  }

  const minX = Math.min(...allX), maxX = Math.max(...allX);
  const minY = Math.min(...allY), maxY = Math.max(...allY);
  const padL = 56, padR = 16, padT = 14, padB = 30;
  const width = 460, height = 196;
  const plotW = width - padL - padR, plotH = height - padT - padB;
  const sx = (x: number) => maxX === minX ? padL + plotW / 2 : padL + ((x - minX) / (maxX - minX)) * plotW;
  const sy = (y: number) => maxY === minY ? padT + plotH / 2 : padT + plotH - ((y - minY) / (maxY - minY)) * plotH;

  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
  svg.setAttribute('class', 'history-chart-svg');
  svg.setAttribute('role', 'img');
  svg.setAttribute('aria-label', `${table.set} ${table.field} ${table.component} history chart`);

  const addEl = (tag: string, attrs: Record<string, string | number>, text?: string) => {
    const el = document.createElementNS(ns, tag);
    for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, String(v));
    if (text !== undefined) el.textContent = text;
    svg.append(el);
    return el;
  };

  // Grid & axes
  addEl('rect', { x: padL, y: padT, width: plotW, height: plotH, fill: '#fafcff', stroke: '#dbe3ee', 'stroke-width': 1 });
  for (let i = 1; i < 4; i++) {
    const gy = padT + (plotH * i) / 4;
    addEl('line', { x1: padL, y1: gy, x2: padL + plotW, y2: gy, stroke: '#edf2f8', 'stroke-width': 1 });
  }
  addEl('text', { x: padL - 6, y: padT + 8, 'text-anchor': 'end', fill: '#5b6f86', 'font-size': 9 }, formatMetric(maxY));
  addEl('text', { x: padL - 6, y: padT + plotH, 'text-anchor': 'end', fill: '#5b6f86', 'font-size': 9 }, formatMetric(minY));
  const xLabel = table.xAxisLabel && table.xAxisLabel !== 'Time' ? table.xAxisLabel : 'time';
  const xUnitStr = table.xAxisUnit && table.xAxisUnit !== '/' ? ` (${table.xAxisUnit})` : '';
  const xPrefix = xLabel === 'time' ? 't=' : `${xLabel}=`;
  addEl('text', { x: padL, y: height - 8, 'text-anchor': 'start', fill: '#5b6f86', 'font-size': 9 }, `${xPrefix}${formatMetric(minX)}`);
  addEl('text', { x: padL + plotW, y: height - 8, 'text-anchor': 'end', fill: '#5b6f86', 'font-size': 9 }, `${xPrefix}${formatMetric(maxX)}`);
  addEl('text', { x: padL + plotW / 2, y: height - 8, 'text-anchor': 'middle', fill: '#7a8ca2', 'font-size': 9 },
    `${table.component}${unit && unit !== '/' ? ` (${unit})` : ''} vs ${xLabel}${xUnitStr}`);

  const maxPlotted = Math.min(seriesCount, 12);
  for (let c = 0; c < maxPlotted; c++) {
    const pts = pointsBySeries[c]!;
    if (!pts.length) continue;
    const color = SERIES_PALETTE[c % SERIES_PALETTE.length]!;
    if (pts.length > 1) {
      addEl('polyline', {
        points: pts.map(([x, y]) => `${sx(x).toFixed(1)},${sy(y).toFixed(1)}`).join(' '),
        fill: 'none', stroke: color, 'stroke-width': 1.8, 'stroke-linejoin': 'round', 'stroke-linecap': 'round',
      });
    }
    for (const [x, y] of pts.slice(0, 80)) {
      addEl('circle', { cx: sx(x).toFixed(1), cy: sy(y).toFixed(1), r: 2.4, fill: color });
    }
  }
  container.append(svg);

  const legend = document.createElement('div');
  legend.className = 'history-legend';
  for (let c = 0; c < maxPlotted; c++) {
    const chip = document.createElement('span');
    chip.className = 'history-legend-item';
    const dot = document.createElement('i');
    dot.style.background = SERIES_PALETTE[c % SERIES_PALETTE.length]!;
    const label = document.createElement('span');
    label.textContent = table.columns[c + 1] ?? `Entry ${c + 1}`;
    chip.append(dot, label);
    legend.append(chip);
  }
  if (seriesCount > maxPlotted) {
    const more = document.createElement('span');
    more.className = 'muted';
    more.textContent = `+${seriesCount - maxPlotted} more in table / CSV`;
    legend.append(more);
  }
  container.append(legend);
}

export function renderHistoryTable(container: HTMLElement, table: HistoryResultTable): void {
  container.replaceChildren();
  const el = document.createElement('table');
  el.className = 'history-table';
  const thead = document.createElement('thead');
  const headRow = document.createElement('tr');
  for (const col of table.columns) {
    const th = document.createElement('th');
    th.textContent = col;
    headRow.append(th);
  }
  thead.append(headRow);
  const tbody = document.createElement('tbody');
  const limit = Math.min(table.rows.length, 250);
  for (let r = 0; r < limit; r++) {
    const tr = document.createElement('tr');
    for (const cell of table.rows[r]!) {
      const td = document.createElement('td');
      td.textContent = cell === null || cell === undefined ? '' : typeof cell === 'number' ? formatMetric(cell) : String(cell);
      tr.append(td);
    }
    tbody.append(tr);
  }
  el.append(thead, tbody);
  container.append(el);
  if (table.rows.length > limit) {
    const note = document.createElement('p');
    note.className = 'hint';
    note.textContent = `Showing first ${limit} of ${table.rows.length} rows. Download CSV/TSV for the complete table.`;
    container.append(note);
  }
}
