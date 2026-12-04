import type { PostProcessingOverviewView, ResultSetView } from './advancedPostEditor';
import type { HistorySeriesSummary } from './resultsHistory';
import { createSymbolElement, type SymbolId } from './symbols';

export interface ResultsTreeFieldRef {
  name: string;
  component: string;
  step: number;
  increment: number;
  time: number;
}

export interface ResultsTreeData {
  hasProject: boolean;
  readOnly: boolean;
  fields: ResultsTreeFieldRef[];
  selectedFieldIndex: number | null;
  resultSets: ResultSetView[];
  postProcessing: PostProcessingOverviewView | null;
  histories: HistorySeriesSummary[];
  hasFrd: boolean;
}

export interface ResultsTreeHandlers {
  onSelectField(fieldIndex: number): void;
  onActivateResultSet(resultSetId: string): void;
  onFocusCard(cardId: string): void;
  onOpenHistory(series: HistorySeriesSummary): void;
  onOpenFatigue(): void;
}

export type ResultsTreeEntryKind =
  | 'group'
  | 'result-set'
  | 'field'
  | 'card'
  | 'history'
  | 'fatigue';

export interface ResultsTreeEntry {
  key: string;
  label: string;
  badge?: string | undefined;
  symbol: SymbolId;
  active?: boolean;
  kind: ResultsTreeEntryKind;
  fieldIndex?: number;
  resultSetId?: string;
  cardId?: string;
  historySeries?: HistorySeriesSummary;
}

export interface ResultsTreeBranch {
  key: string;
  label: string;
  symbol: SymbolId;
  count: number;
  defaultOpen: boolean;
  entries: ResultsTreeEntry[];
}

/**
 * Focuses a single M09 card inside `container` while collapsing unrelated M09 cards
 * so the Results panel stays uncluttered without removing any card from the DOM.
 */
export function focusResultsCard(container: HTMLElement, cardId: string): void {
  const cards = container.querySelectorAll<HTMLDetailsElement>('details.m09-card');
  let target: HTMLDetailsElement | null = null;
  cards.forEach(card => {
    const isTarget = card.id === cardId;
    card.open = isTarget;
    if (isTarget) target = card;
  });
  (target as HTMLDetailsElement | null)?.scrollIntoView?.({ block: 'nearest' });
}

/** Builds a clean grouped Results Explorer Tree model from current workspace state. */
export function buildResultsTreeBranches(data: ResultsTreeData): ResultsTreeBranch[] {
  if (!data.hasProject) return [];
  const branches: ResultsTreeBranch[] = [];

  if (data.resultSets.length > 0) {
    branches.push({
      key: 'results/sets',
      label: 'Result Sets',
      symbol: 'results',
      count: data.resultSets.length,
      defaultOpen: data.resultSets.length > 1,
      entries: data.resultSets.map(rs => ({
        key: `results/set/${rs.id}`,
        label: rs.name,
        badge: rs.active ? 'Active' : rs.source,
        symbol: 'results',
        active: rs.active,
        kind: 'result-set',
        resultSetId: rs.id,
      })),
    });
  }

  branches.push({
    key: 'results/fields',
    label: 'Fields & Frames',
    symbol: 'field-output',
    count: data.fields.length,
    defaultOpen: true,
    entries: data.fields.map((f, idx) => ({
      key: `results/field/${idx}`,
      label: f.component && f.component !== f.name ? `${f.name} · ${f.component}` : f.name,
      badge: `S${f.step}.${f.increment}`,
      symbol: 'field-output',
      active: data.selectedFieldIndex === idx,
      kind: 'field',
      fieldIndex: idx,
    })),
  });

  if (!data.readOnly) {
    const derivedCount = data.postProcessing?.derivedFields.length ?? 0;
    const annoCount = data.postProcessing?.annotations.length ?? 0;
    const tfCount = data.postProcessing?.transformations.length ?? 0;
    branches.push({
      key: 'results/tools',
      label: 'Post-Processing Cards',
      symbol: 'geometry',
      count: 6,
      defaultOpen: data.hasFrd,
      entries: [
        {
          key: 'results/card/m09-presentation-card',
          label: 'View, Legend & Capture',
          badge: data.postProcessing?.viewSettings.colorMap,
          symbol: 'projection',
          kind: 'card',
          cardId: 'm09-presentation-card',
        },
        {
          key: 'results/card/m09-geometry-views-card',
          label: 'Section Cut, Explode & Transforms',
          badge: tfCount > 0 ? `${tfCount}` : undefined,
          symbol: 'geometry',
          kind: 'card',
          cardId: 'm09-geometry-views-card',
        },
        {
          key: 'results/card/m09-derived-fields-card',
          label: 'Derived Fields',
          badge: derivedCount > 0 ? `${derivedCount}` : undefined,
          symbol: 'amplitude',
          kind: 'card',
          cardId: 'm09-derived-fields-card',
        },
        {
          key: 'results/card/m09-annotations-card',
          label: 'Annotations & Query',
          badge: annoCount > 0 ? `${annoCount}` : undefined,
          symbol: 'node-set',
          kind: 'card',
          cardId: 'm09-annotations-card',
        },
        {
          key: 'results/card/m09-animation-card',
          label: 'Animation',
          symbol: 'step',
          kind: 'card',
          cardId: 'm09-animation-card',
        },
        {
          key: 'results/card/m09-result-sets-card',
          label: 'Manage Result Sets',
          badge: data.resultSets.length > 0 ? `${data.resultSets.length}` : undefined,
          symbol: 'results',
          kind: 'card',
          cardId: 'm09-result-sets-card',
        },
      ],
    });
  }

  if (data.histories.length > 0) {
    branches.push({
      key: 'results/histories',
      label: 'Histories',
      symbol: 'history-output',
      count: data.histories.length,
      defaultOpen: true,
      entries: data.histories.map((h, idx) => ({
        key: `results/history/${idx}:${h.set}:${h.field}:${h.component}`,
        label: `${h.set} · ${h.field} · ${h.component}`,
        badge: h.isDerived ? 'Derived' : `${h.samples}`,
        symbol: 'history-output',
        kind: 'history',
        historySeries: h,
      })),
    });
  }

  branches.push({
    key: 'results/fatigue',
    label: 'Fatigue & Durability',
    symbol: 'results',
    count: 1,
    defaultOpen: false,
    entries: [
      {
        key: 'results/fatigue/open',
        label: 'Open Fatigue Workspace (S-N / Goodman / Haigh)',
        symbol: 'results',
        kind: 'fatigue',
      },
    ],
  });

  return branches;
}

/** Renders the interactive Results Explorer Tree into `container`. */
export function renderResultsTree(
  container: HTMLElement,
  data: ResultsTreeData,
  handlers: ResultsTreeHandlers,
): void {
  const previousOpen = new Set<string>();
  container.querySelectorAll<HTMLDetailsElement>('details[open]').forEach(d => {
    if (d.dataset.key) previousOpen.add(d.dataset.key);
  });
  const hadPrevious = container.querySelector('details') !== null;
  const prevHasFrd = container.dataset.hasFrd === '1';
  const frdJustLoaded = !prevHasFrd && data.hasFrd;
  container.dataset.hasFrd = data.hasFrd ? '1' : '0';
  container.replaceChildren();

  const branches = buildResultsTreeBranches(data);
  if (branches.length === 0) {
    const empty = document.createElement('p');
    empty.className = 'muted';
    empty.textContent = 'Open a project with solver results to browse fields and histories.';
    container.append(empty);
    return;
  }

  for (const branch of branches) {
    const details = document.createElement('details');
    details.className = 'results-tree-branch';
    details.dataset.key = branch.key;
    details.open = (hadPrevious && !frdJustLoaded) ? previousOpen.has(branch.key) : branch.defaultOpen;

    const summary = document.createElement('summary');
    summary.className = 'results-tree-summary';
    const icon = document.createElement('span');
    icon.className = 'tree-icon';
    icon.setAttribute('aria-hidden', 'true');
    icon.append(createSymbolElement(branch.symbol, 'ppm-symbol'));
    const label = document.createElement('span');
    label.className = 'tree-label';
    label.textContent = branch.label;
    const count = document.createElement('span');
    count.className = 'tree-count';
    count.textContent = String(branch.count);
    summary.append(icon, label, count);
    details.append(summary);

    if (branch.entries.length === 0) {
      const hint = document.createElement('p');
      hint.className = 'muted results-tree-empty';
      hint.textContent = 'No entries available yet.';
      details.append(hint);
    } else {
      for (const entry of branch.entries) {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'tree-item-btn results-tree-item';
        if (entry.active) btn.classList.add('selected');
        btn.dataset.key = entry.key;

        const eIcon = document.createElement('span');
        eIcon.className = 'tree-icon';
        eIcon.setAttribute('aria-hidden', 'true');
        eIcon.append(createSymbolElement(entry.symbol, 'ppm-symbol'));
        const eLabel = document.createElement('span');
        eLabel.className = 'tree-item-label';
        eLabel.textContent = entry.label;
        btn.append(eIcon, eLabel);

        if (entry.badge) {
          const b = document.createElement('span');
          b.className = 'tree-count';
          b.textContent = entry.badge;
          btn.append(b);
        }

        btn.onclick = () => {
          if (entry.kind === 'field' && entry.fieldIndex !== undefined) {
            handlers.onSelectField(entry.fieldIndex);
          } else if (entry.kind === 'result-set' && entry.resultSetId) {
            handlers.onActivateResultSet(entry.resultSetId);
          } else if (entry.kind === 'card' && entry.cardId) {
            handlers.onFocusCard(entry.cardId);
          } else if (entry.kind === 'history' && entry.historySeries) {
            handlers.onOpenHistory(entry.historySeries);
          } else if (entry.kind === 'fatigue') {
            handlers.onOpenFatigue();
          }
        };
        details.append(btn);
      }
    }
    container.append(details);
  }
}
