export interface StaticStepView {
  name: string; active: boolean; nlgeom: boolean; incrementationType: string; timePeriod: number; initialTimeIncrement: number;
  minTimeIncrement: number; maxTimeIncrement: number; maxIncrements: number; boundaries: number; loads: number;
  fieldOutputs: number; historyOutputs: number; solverType: string; outputFrequency: number; runAnalysis: boolean;
}
const defaultFrequency = -2147483648;
const defaults = { nlgeom: false, incrementationType: 'Default', timePeriod: 1, initialTimeIncrement: 1, minTimeIncrement: 1e-5, maxTimeIncrement: 1e30, maxIncrements: 100, solverType: 'Default', outputFrequency: defaultFrequency };

export function renderStepEditor(parent: HTMLElement, kind: string, steps: StaticStepView[], selected: { name: string } | undefined, error: string | null | undefined, apply: HTMLButtonElement): void {
  const hint = (root: HTMLElement, text: string) => { const node = document.createElement('p'); node.className = 'hint'; node.textContent = text; root.append(node); return node; };
  const input = (root: HTMLElement, name: string, label: string, value: string | number, numeric = false) => {
    const wrapper = document.createElement('label'); wrapper.className = 'field'; wrapper.textContent = label;
    const node = document.createElement('input'); node.name = name; node.type = numeric ? 'number' : 'text'; node.required = true; node.value = String(value);
    if (numeric) node.step = 'any'; else node.maxLength = 128;
    wrapper.append(node); root.append(wrapper); return node;
  };
  const select = (root: HTMLElement, name: string, label: string, options: string[], value?: string) => {
    const wrapper = document.createElement('label'); wrapper.className = 'field'; wrapper.textContent = label;
    const node = document.createElement('select'); node.name = name; node.required = true;
    options.forEach(option => node.add(new Option(option, option))); if (value && options.includes(value)) node.value = value;
    wrapper.append(node); root.append(wrapper); return node;
  };
  if (error) { hint(parent, error); apply.disabled = true; return; }
  const choice = kind === 'step-add' ? null : select(parent, 'step', kind === 'step-copy-conditions' ? 'Source step' : 'Static step', steps.map(step => step.name), selected?.name);
  const panel = document.createElement('div'); parent.append(panel);
  const build = () => {
    panel.replaceChildren();
    const current = steps.find(step => step.name === choice?.value);
    apply.disabled = kind !== 'step-add' && !current;
    if (kind !== 'step-add' && !current) { hint(panel, 'Create a static step first.'); return; }
    if (kind === 'step-remove') { hint(panel, `Remove ${current!.name} and its conditions/output requests. Named mesh regions remain available. Undo restores the step.`); return; }
    if (kind === 'step-active') { select(panel, 'active', 'Export state', ['Active', 'Inactive'], current!.active ? 'Active' : 'Inactive'); hint(panel, 'Inactive steps remain in the project and are omitted from solver input.'); return; }
    if (kind === 'step-duplicate') { input(panel, 'newName', 'Duplicate step name', current!.name + '-copy'); hint(panel, 'Append an independent copy, including settings, supports, loads and output requests.'); return; }
    if (kind === 'step-copy-conditions') {
      const target = select(panel, 'targetStep', 'Target step', steps.filter(step => step.name !== current!.name).map(step => step.name));
      const note = hint(panel, '');
      const update = () => {
        const to = steps.find(step => step.name === target.value);
        apply.disabled = !to;
        note.textContent = to ? `Replace ${to.name}’s ${to.boundaries} supports and ${to.loads} loads with independent copies of ${current!.name}’s ${current!.boundaries} supports and ${current!.loads} loads. Target settings and output requests stay in place.` : 'Choose a different target step.';
      };
      target.onchange = update; update(); return;
    }
    const value = current ?? { ...defaults, nlgeom: steps.filter(step => step.active).at(-1)?.nlgeom ?? false, name: 'New-step' };
    input(panel, 'name', 'Static step name', value.name);
    select(panel, 'nlgeom', 'Geometric nonlinearity (NLGEOM)', ['No', 'Yes'], value.nlgeom ? 'Yes' : 'No');
    const mode = select(panel, 'incrementationType', 'Incrementation', ['Default', 'Automatic', 'Direct'], value.incrementationType);
    const period = input(panel, 'timePeriod', 'Time period', value.timePeriod, true);
    const initial = input(panel, 'initialTimeIncrement', 'Initial increment', value.initialTimeIncrement, true);
    const minimum = input(panel, 'minTimeIncrement', 'Minimum increment', value.minTimeIncrement, true);
    const maximum = input(panel, 'maxTimeIncrement', 'Maximum increment', value.maxTimeIncrement, true);
    const increments = input(panel, 'maxIncrements', 'Maximum number of increments', value.maxIncrements, true); increments.step = '1'; increments.min = '1'; increments.max = '1000000';
    select(panel, 'solverType', 'Solver backend', ['Default', 'PaStiX', 'Pardiso', 'Spooles', 'IterativeScaling', 'IterativeCholesky'], value.solverType);
    const frequencyMode = select(panel, 'frequencyMode', 'Output frequency', ['Default', 'Custom'], value.outputFrequency === defaultFrequency ? 'Default' : 'Custom');
    const frequency = input(panel, 'outputFrequency', 'Output frequency value', value.outputFrequency === defaultFrequency ? 1 : value.outputFrequency, true); frequency.step = '1'; frequency.min = '0'; frequency.max = '1000000';
    const toggle = (node: HTMLInputElement, visible: boolean) => { node.disabled = !visible; node.required = visible; node.parentElement!.hidden = !visible; };
    const modeChanged = () => { [period, initial, increments].forEach(node => toggle(node, mode.value !== 'Default')); [minimum, maximum].forEach(node => toggle(node, mode.value === 'Automatic')); };
    mode.onchange = modeChanged; modeChanged();
    const frequencyChanged = () => toggle(frequency, frequencyMode.value === 'Custom'); frequencyMode.onchange = frequencyChanged; frequencyChanged();
    if (kind === 'step-add') {
      select(panel, 'copyPrevious', 'Copy last step supports and loads', ['No', 'Yes'], 'No');
      hint(panel, steps.length ? `Copy source: ${steps.at(-1)!.name}. New steps get default output requests; duplication copies the original requests.` : 'The first step starts without supports or loads.');
    }
    hint(panel, 'Default uses solver increments. Direct uses period/initial increment; Automatic also uses minimum/maximum. Unused stored values are retained. Choose a backend available in your external solver. NLGEOM cannot be switched off after an earlier active nonlinear step.');
    if (current && !current.runAnalysis) hint(panel, 'This step retains its existing No Analysis flag; this editor does not change that flag.');
  };
  if (choice) choice.onchange = build;
  build();
}

export function stepMutation(form: HTMLFormElement, action: string, steps: StaticStepView[]): Record<string, unknown> {
  const data = new FormData(form); const text = (name: string) => String(data.get(name) ?? '');
  const base: Record<string, unknown> = { action, name: text('name') || text('step'), step: text('step') };
  if (action === 'step-duplicate') return { ...base, newName: text('newName') };
  if (action === 'step-active') return { ...base, active: text('active') === 'Active' };
  if (action === 'step-copy-conditions') return { ...base, targetStep: text('targetStep') };
  if (action === 'step-remove') return base;
  const original = steps.find(step => step.name === text('step')) ?? defaults;
  const numeric = (name: 'timePeriod' | 'initialTimeIncrement' | 'minTimeIncrement' | 'maxTimeIncrement' | 'maxIncrements') => data.has(name) ? Number(data.get(name)) : original[name];
  const settings = { name: text('name'), nlgeom: text('nlgeom') === 'Yes', incrementationType: text('incrementationType'),
    timePeriod: numeric('timePeriod'), initialTimeIncrement: numeric('initialTimeIncrement'), minTimeIncrement: numeric('minTimeIncrement'),
    maxTimeIncrement: numeric('maxTimeIncrement'), maxIncrements: numeric('maxIncrements'), solverType: text('solverType'),
    outputFrequency: text('frequencyMode') === 'Default' ? defaultFrequency : Number(data.get('outputFrequency')) };
  return { ...base, stepSettings: settings, ...(action === 'step-add' ? { copyPrevious: text('copyPrevious') === 'Yes' } : {}) };
}
