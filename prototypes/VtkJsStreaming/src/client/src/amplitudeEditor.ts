export interface AmplitudeSummary { name: string; timeSpan: string; shiftX: number; shiftY: number; points: number; dependents: string[]; active: boolean }
export interface AmplitudeTarget { step: string; name: string; kind: string; amplitude: string }
interface Curve { name: string; timeSpan: string; shiftX: number; shiftY: number; points: number[][] }

export function parseAmplitudeRows(text: string): number[][] {
  const lines = text.trim().split(/\r?\n/).filter(line => line.trim().length);
  if (!text.trim() || lines.length > 4000) throw new Error('Enter 1–4000 time/value rows.');
  return lines.map(line => {
    const cells = line.trim().split(/[,\t ]+/);
    if (cells.length !== 2 || cells.some(cell => !/^[+-]?(?:\d+\.?\d*|\.\d+)(?:[eEdD][+-]?\d+)?$/.test(cell))) throw new Error('Each row needs two numbers: time, amplitude.');
    const values = cells.map(cell => Number(cell.replace(/[dD]/g, 'e')));
    if (values.some(value => !Number.isFinite(value))) throw new Error('Curve values must be finite.');
    return values;
  });
}

export function renderAmplitudeEditor(parent: HTMLElement, kind: string, state: { revision: number; amplitudes?: AmplitudeSummary[]; amplitudeTargets?: AmplitudeTarget[]; amplitudeEditingError?: string | null },
  selected: { name: string; step: string | null; editor: string | null } | undefined,
  request: (path: string, init?: RequestInit) => Promise<Response>, revision: () => number, apply: HTMLButtonElement): () => void {
  let pending: AbortController | null = null;
  const hint = (root: HTMLElement, text: string) => { const node = document.createElement('p'); node.className = 'hint'; node.textContent = text; root.append(node); return node; };
  const input = (root: HTMLElement, name: string, title: string, value: string | number, type = 'text') => {
    const label = document.createElement('label'); label.className = 'field'; label.textContent = title;
    const node = document.createElement('input'); node.name = name; node.type = type; node.required = true; node.value = String(value);
    if (type === 'number') node.step = 'any'; else node.maxLength = 80;
    label.append(node); root.append(label); return node;
  };
  const select = (root: HTMLElement, name: string, title: string, values: string[], value?: string) => {
    const label = document.createElement('label'); label.className = 'field'; label.textContent = title;
    const node = document.createElement('select'); node.name = name; node.required = true;
    values.forEach(value => node.add(new Option(value, value))); if (value && values.includes(value)) node.value = value;
    label.append(node); root.append(label); return node;
  };
  const curves = state.amplitudes ?? [];
  if (state.amplitudeEditingError) { hint(parent, state.amplitudeEditingError); apply.disabled = true; return () => {}; }
  if (kind === 'amplitude-assign') {
    const targets = state.amplitudeTargets ?? [];
    const initial = targets.find(target => target.name === selected?.name && target.step === selected?.step) ?? targets[0];
    const category = select(parent, 'targetKind', 'Condition type', ['Support', 'NodalForce'], initial?.kind);
    category.options[1]!.text = 'Nodal force';
    const step = select(parent, 'step', 'Analysis step', [...new Set(targets.map(target => target.step))], initial?.step);
    const name = select(parent, 'name', 'Condition', []);
    const amplitude = select(parent, 'amplitudeName', 'Amplitude', ['Default', ...curves.filter(curve => curve.active).map(curve => curve.name)]);
    const note = hint(parent, '');
    const updateCurve = () => {
      const target = targets.find(target => target.kind === category.value && target.step === step.value && target.name === name.value);
      const available = ['Default', ...curves.filter(curve => curve.active).map(curve => curve.name)];
      amplitude.replaceChildren(...available.map(value => new Option(value, value)));
      if (target && !available.includes(target.amplitude)) amplitude.add(new Option(target.amplitude + ' (inactive)', target.amplitude));
      const preferred = selected?.editor === 'amplitude' && available.includes(selected.name) ? selected.name : target?.amplitude ?? 'Default';
      amplitude.value = preferred;
      note.textContent = `Current curve: ${target?.amplitude ?? 'none'}. Assignment changes this condition in this step. Default uses the solver’s default variation.`;
      valid();
    };
    const valid = () => { apply.disabled = !name.value || (amplitude.value !== 'Default' && !curves.some(curve => curve.name === amplitude.value && curve.active)); };
    const update = () => {
      name.replaceChildren(...targets.filter(target => target.kind === category.value && target.step === step.value).map(target => new Option(target.name, target.name)));
      if (initial?.kind === category.value && initial.step === step.value) name.value = initial.name;
      updateCurve();
    };
    category.onchange = step.onchange = update; name.onchange = updateCurve; amplitude.onchange = valid; update();
    return () => {};
  }
  const name = kind === 'amplitude-add' ? input(parent, 'name', 'Amplitude name', 'Amplitude-1') : select(parent, 'name', 'Amplitude', curves.map(curve => curve.name), selected?.name);
  const panel = document.createElement('div'); parent.append(panel);
  const build = (curve: Curve) => {
    panel.replaceChildren();
    if (kind === 'amplitude-save') input(panel, 'newName', 'Amplitude name', curve.name);
    const span = select(panel, 'timeSpan', 'Time basis', ['StepTime', 'TotalTime'], curve.timeSpan);
    span.options[0]!.text = 'Step time'; span.options[1]!.text = 'Total time';
    const shiftX = input(panel, 'shiftX', 'Time shift', curve.shiftX, 'number');
    const shiftY = input(panel, 'shiftY', 'Amplitude shift', curve.shiftY, 'number');
    const label = document.createElement('label'); label.className = 'field'; label.textContent = 'Time, amplitude — one pair per row (paste rows or tab-separated columns)';
    const rows = document.createElement('textarea'); rows.name = 'amplitudeRows'; rows.rows = 8; rows.maxLength = 512000; rows.required = true; rows.value = curve.points.map(row => row.join(', ')).join('\n'); label.append(rows); panel.append(label);
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); svg.setAttribute('viewBox', '0 0 360 190'); svg.setAttribute('role', 'img'); svg.setAttribute('aria-label', 'Amplitude curve preview'); svg.style.width = '100%'; panel.append(svg);
    const message = hint(panel, '');
    const preview = () => {
      svg.replaceChildren();
      try {
        const points = parseAmplitudeRows(rows.value); const dx = Number(shiftX.value); const dy = Number(shiftY.value);
        if (!shiftX.value || !shiftY.value || !Number.isFinite(dx) || !Number.isFinite(dy)) throw new Error('Enter finite shifts.');
        points.forEach((point, index) => { if (point[0]! < 0 || index > 0 && point[0]! <= points[index - 1]![0]!) throw new Error('Times must be nonnegative and strictly increasing.'); });
        const shifted = points.map(point => [point[0]! + dx, point[1]! + dy]);
        if (shifted.some((point, index) => point.some(value => !Number.isFinite(value)) || index > 0 && point[0]! <= shifted[index - 1]![0]!)) throw new Error('Shifted times/values must remain finite and increasing.');
        const xs = shifted.map(point => point[0]!); const ys = shifted.map(point => point[1]!);
        const minX = Math.min(...xs), maxX = Math.max(...xs), minY = Math.min(...ys), maxY = Math.max(...ys);
        const scale = (value: number, low: number, high: number) => high === low ? .5 : Number.isFinite(high - low) ? (value - low) / (high - low) : (value / 2 - low / 2) / (high / 2 - low / 2);
        const line = document.createElementNS(svg.namespaceURI, 'polyline');
        line.setAttribute('points', shifted.map(point => `${25 + scale(point[0]!, minX, maxX) * 310},${155 - scale(point[1]!, minY, maxY) * 130}`).join(' '));
        line.setAttribute('fill', 'none'); line.setAttribute('stroke', '#437fdb'); line.setAttribute('stroke-width', '2'); svg.append(line);
        const text = document.createElementNS(svg.namespaceURI, 'text'); text.setAttribute('x', '12'); text.setAttribute('y', '180'); text.setAttribute('fill', 'currentColor'); text.setAttribute('font-size', '11');
        text.textContent = `Time ${minX.toPrecision(4)}–${maxX.toPrecision(4)} · amplitude ${minY.toPrecision(4)}–${maxY.toPrecision(4)}`; svg.append(text);
        message.textContent = `${points.length} points. Relative piecewise-linear curve, with shifts applied in this preview. ${span.value === 'StepTime' ? 'Time starts at each step where the curve is applied.' : 'Time continues across analysis steps.'}`;
        apply.disabled = false;
      } catch (error) { message.textContent = error instanceof Error ? error.message : 'Invalid curve.'; apply.disabled = true; }
    };
    rows.oninput = shiftX.oninput = shiftY.oninput = span.onchange = preview; preview();
  };
  const update = () => {
    pending?.abort(); panel.replaceChildren(); apply.disabled = true;
    const current = curves.find(curve => curve.name === name.value);
    if (kind === 'amplitude-remove') {
      hint(panel, current ? current.dependents.length ? 'In use by: ' + current.dependents.join(', ') + '. Reassign these conditions before removal.' : 'Remove this unused curve. Undo restores it.' : 'No amplitudes available.');
      apply.disabled = !current || current.dependents.length > 0; return;
    }
    if (kind === 'amplitude-rename') { input(panel, 'newName', 'New amplitude name', current?.name ?? ''); hint(panel, 'Linked conditions keep this curve after renaming.'); apply.disabled = !current; return; }
    if (kind === 'amplitude-add') { build({ name: name.value, timeSpan: 'StepTime', shiftX: 0, shiftY: 0, points: [[0, 0], [1, 1]] }); return; }
    if (!current) { hint(panel, 'No amplitudes available. Create a curve first.'); return; }
    if (current.points > 4000) { hint(panel, 'This curve exceeds the editor limit of 4000 points; it remains preserved.'); return; }
    hint(panel, 'Loading curve…');
    const controller = new AbortController(); pending = controller;
    void (async () => {
      try {
        const reply = await (await request('/api/workspace/amplitude?name=' + encodeURIComponent(current.name), { signal: controller.signal })).json() as { revision: number; curve: Curve };
        if (!controller.signal.aborted && panel.isConnected && reply.revision === state.revision && revision() === state.revision) build(reply.curve);
      } catch (error) { if (!controller.signal.aborted && panel.isConnected) { panel.replaceChildren(); hint(panel, error instanceof Error ? error.message : 'Cannot load curve.'); } }
    })();
  };
  if (name instanceof HTMLSelectElement) name.onchange = update;
  update(); return () => pending?.abort();
}
