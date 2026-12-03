export interface AutomationPromptView {
  caption: string;
  text: string;
  buttons: string;
  refused: boolean;
  answer?: string | null;
}

export interface AutomationArtifactView {
  relativePath: string;
  bytes: number;
}

export interface AutomationRunReportView {
  runId: string;
  ownerId: string;
  projectId?: string | null;
  kind: string;
  status: string;
  exitCode: number;
  exitStatus: string;
  readOnly: boolean;
  recordScript: boolean;
  strictPrompts: boolean;
  isRerun: boolean;
  revisionBefore?: number | null;
  revisionAfter?: number | null;
  commandsRecorded: number;
  startedUtc: string;
  finishedUtc?: string | null;
  durationMs: number;
  stdout: string;
  stderr: string;
  outputTruncated: boolean;
  prompts: AutomationPromptView[];
  artifacts: AutomationArtifactView[];
  error?: string | null;
  scriptPreview?: string | null;
}

export interface JournalCommandEntryView {
  entryId: string;
  sequence: number;
  timestampUtc: string;
  actor: string;
  kind: string;
  summary: string;
  revisionBefore: number;
  revisionAfter: number;
  pythonCode: string;
  isRecordedScript: boolean;
  partialFailure: boolean;
  partialFailureError?: string | null;
  undone: boolean;
}

export interface ProjectJournalSnapshotView {
  activeCount: number;
  undoneCount: number;
  currentRevision: number;
  entries: JournalCommandEntryView[];
  pythonScript: string;
}

export interface PythonEnumDescriptorView {
  argumentKey: string;
  enumName: string;
  values: string[];
  description: string;
}

export interface PythonApiMethodDescriptorView {
  path: string;
  signature: string;
  returns: string;
  mutatesModel: boolean;
  recordedInJournal: boolean;
  description: string;
  enumArguments: string[];
}

export interface PythonApiCatalogView {
  version: string;
  transportMode: string;
  adapterNotice: string;
  enumVocabulary: PythonEnumDescriptorView[];
  methods: PythonApiMethodDescriptorView[];
}

export interface JournalAutomationHost {
  api: (path: string, init?: RequestInit) => Promise<Response>;
  run: (task: () => Promise<void>) => Promise<void>;
  refreshWorkspace: () => Promise<void>;
  setStatus: (msg: string) => void;
  hasActiveProject: () => boolean;
}

export interface JournalAutomationController {
  refresh: () => Promise<void>;
  getDiagnostics: () => {
    journalActiveCount: number;
    journalUndoneCount: number;
    automationRunCount: number;
    lastExitCode: number | null;
    lastExitStatus: string | null;
    vocabCount: number;
  };
}

/** Maps unattended PrePoMax exit status codes to crisp badge CSS classes. */
export function exitStatusBadgeClass(exitCode: number): string {
  if (exitCode === 0) return 'm11-pill green';
  if (exitCode === 5 || exitCode === 4 || exitCode === 7) return 'm11-pill warn';
  if (exitCode < 0) return 'm11-pill blue';
  return 'm11-pill err';
}

/** Formats exit code + status label cleanly (e.g. "0 · Ok", "5 · PromptRefused"). */
export function formatExitCodeLabel(exitCode: number, exitStatus: string): string {
  return exitCode < 0 ? exitStatus : `${exitCode} · ${exitStatus}`;
}

/** Formats milliseconds into a compact human-readable duration. */
export function formatDurationLabel(durationMs: number): string {
  if (!Number.isFinite(durationMs) || durationMs < 0) return '—';
  return durationMs < 1000 ? `${Math.round(durationMs)} ms` : `${(durationMs / 1000).toFixed(2)} s`;
}

/** Filters API enum vocabulary entries by case-insensitive keyword match. */
export function filterVocabularyEntries(
  entries: readonly PythonEnumDescriptorView[],
  query: string,
): PythonEnumDescriptorView[] {
  const q = query.trim().toLowerCase();
  if (!q) return [...entries];
  return entries.filter(e =>
    e.argumentKey.toLowerCase().includes(q) ||
    e.enumName.toLowerCase().includes(q) ||
    e.description.toLowerCase().includes(q) ||
    e.values.some(v => v.toLowerCase().includes(q)),
  );
}

const STARTER_SCRIPTS: Array<{ label: string; code: string }> = [
  {
    label: 'Material & Step',
    code: `# PrePoMax Python Automation Script (pmx)
pmx.model.materials.add('Auto_Steel', [pmx.create.elastic(210000, 0.3), pmx.create.density(7.85e-9)], description='Scripted S355')
pmx.model.parameters.add('P_Load', 1250.0)
print('Materials:', pmx.model.materials.get_names())
print('Parameters:', pmx.model.parameters.get_names())
`,
  },
  {
    label: 'Export Deck',
    code: `# Export active CalculiX deck into managed pmx.work_directory
pmx.export_to_calculix('scripted_model.inp')
print('Exported scripted_model.inp into', pmx.work_directory)
print('is_rerun =', pmx.is_rerun)
`,
  },
  {
    label: 'Strict Prompt Check',
    code: `# Verifies strict prompt refusal (exit code 5) when sections are missing
for sec in list(pmx.model.sections.get_names()):
    pmx.model.sections.remove([sec])
job = pmx.jobs.add('Strict_Check_Job')
job.run(timeout=30)
`,
  },
];

function el<K extends keyof HTMLElementTagNameMap>(tag: K, className?: string, text?: string): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

export function createJournalAutomationController(
  container: HTMLElement,
  host: JournalAutomationHost,
): JournalAutomationController {
  let journal: ProjectJournalSnapshotView | null = null;
  let runs: AutomationRunReportView[] = [];
  let catalog: PythonApiCatalogView | null = null;
  let lastReport: AutomationRunReportView | null = null;
  let runningRunId: string | null = null;

  const root = el('div', 'm13-root');

  // =========================================================================
  // CARD 1: INTERACTIVE `pmx` PYTHON CONSOLE & SCRIPT RUNNER
  // =========================================================================
  const consoleCard = el('div', 'm11-card');
  const cHead = el('div', 'm11-card-head');
  cHead.append(el('strong', undefined, 'Python Automation Console (pmx)'));
  const dlSdkBtn = el('button', 'm09-chip-btn', 'SDK (.py)'); dlSdkBtn.type = 'button'; dlSdkBtn.id = 'm13-download-sdk';
  dlSdkBtn.onclick = () => void host.run(async () => {
    const resp = await host.api('/api/automation/sdk/prepomax_pmx_sdk.py');
    const url = URL.createObjectURL(await resp.blob());
    const a = document.createElement('a'); a.href = url; a.download = 'prepomax_pmx_sdk.py';
    document.body.append(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    host.setStatus('Downloaded prepomax_pmx_sdk.py client SDK.');
  });
  cHead.append(dlSdkBtn);

  const starterRow = el('div', 'm13-starter-row');
  for (const s of STARTER_SCRIPTS) {
    const b = el('button', 'm09-chip-btn', s.label);
    b.type = 'button';
    b.onclick = () => { scriptInput.value = s.code; };
    starterRow.append(b);
  }

  const scriptInput = el('textarea', 'm13-code-editor');
  scriptInput.id = 'm13-script-input';
  scriptInput.rows = 7;
  scriptInput.spellcheck = false;
  scriptInput.value = STARTER_SCRIPTS[0]!.code;

  const optsRow = el('div', 'm13-opts-row');
  const mkCheck = (id: string, label: string, checked: boolean) => {
    const lbl = el('label', 'm13-check');
    const cb = el('input'); cb.type = 'checkbox'; cb.id = id; cb.checked = checked;
    lbl.append(cb, document.createTextNode(label));
    return { lbl, cb };
  };
  const optRecord = mkCheck('m13-opt-record', 'Record script', true);
  const optReadOnly = mkCheck('m13-opt-readonly', 'Read-only', false);
  const optStrict = mkCheck('m13-opt-strict', 'Strict prompts', true);
  optsRow.append(optRecord.lbl, optReadOnly.lbl, optStrict.lbl);

  const runActions = el('div', 'm11-actions-row');
  const runBtn = el('button', 'm09-btn primary', 'Run Python'); runBtn.type = 'button'; runBtn.id = 'm13-run-script';
  const cancelBtn = el('button', 'm09-btn danger', 'Cancel'); cancelBtn.type = 'button'; cancelBtn.id = 'm13-cancel-run'; cancelBtn.hidden = true;
  runActions.append(runBtn, cancelBtn);

  const runOutput = el('div', 'm13-run-output'); runOutput.id = 'm13-run-output';

  runBtn.onclick = () => void host.run(async () => {
    const code = scriptInput.value.trim();
    if (!code) throw new Error('Enter Python code to run.');
    cancelBtn.hidden = false;
    try {
      const resp = await host.api('/api/workspace/automation/run', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          code,
          recordScript: optRecord.cb.checked,
          readOnly: optReadOnly.cb.checked,
          strictPrompts: optStrict.cb.checked,
          timeoutSeconds: 60,
        }),
      });
      const data = await resp.json() as {
        running: boolean;
        runId: string;
        report?: AutomationRunReportView | null;
        journal?: ProjectJournalSnapshotView | null;
      };
      runningRunId = data.running ? data.runId : null;
      if (data.report) {
        lastReport = data.report;
        runs = [data.report, ...runs.filter(r => r.runId !== data.report!.runId)];
      }
      if (data.journal) journal = data.journal;
      renderRunOutput();
      renderJournal();
      if (data.report && data.report.revisionAfter !== data.report.revisionBefore) {
        await host.refreshWorkspace();
      }
      host.setStatus(`Python script exited: ${data.report ? formatExitCodeLabel(data.report.exitCode, data.report.exitStatus) : data.runId}.`);
    } finally {
      cancelBtn.hidden = true;
      runningRunId = null;
    }
  });

  cancelBtn.onclick = () => {
    if (!runningRunId) return;
    const rid = runningRunId;
    void host.api(`/api/workspace/automation/runs/${rid}/cancel`, { method: 'POST' });
  };

  consoleCard.append(cHead, starterRow, scriptInput, optsRow, runActions, runOutput);

  // =========================================================================
  // CARD 2: DURABLE COMMAND JOURNAL, EXPORT & REPLAY / REGENERATE
  // =========================================================================
  const journalCard = el('div', 'm11-card');
  const jHead = el('div', 'm11-card-head');
  jHead.append(el('strong', undefined, 'Command Journal & Replay'));
  const jSummary = el('span', 'm11-pill blue', '0 active'); jSummary.id = 'm13-journal-summary';
  jHead.append(jSummary);

  const jActions = el('div', 'm11-actions-row');
  const exportBtn = el('button', 'm09-chip-btn', 'Export .py'); exportBtn.type = 'button'; exportBtn.id = 'm13-journal-download';
  const replayBtn = el('button', 'm09-chip-btn primary', 'Replay'); replayBtn.type = 'button'; replayBtn.id = 'm13-journal-replay';
  const regenBtn = el('button', 'm09-chip-btn', 'Regenerate'); regenBtn.type = 'button'; regenBtn.id = 'm13-journal-regen';

  exportBtn.onclick = () => void host.run(async () => {
    const resp = await host.api('/api/workspace/journal/script');
    const url = URL.createObjectURL(await resp.blob());
    const a = document.createElement('a'); a.href = url; a.download = 'prepomax-journal.py';
    document.body.append(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    host.setStatus('Downloaded Python command journal (prepomax-journal.py).');
  });

  replayBtn.onclick = () => void host.run(async () => {
    const resp = await host.api('/api/workspace/journal/replay', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ strictPrompts: optStrict.cb.checked, resetModelFromInitialImport: false }),
    });
    const data = await resp.json() as { report: AutomationRunReportView; journal: ProjectJournalSnapshotView };
    lastReport = data.report;
    journal = data.journal;
    runs = [data.report, ...runs.filter(r => r.runId !== data.report.runId)];
    renderRunOutput();
    renderJournal();
    await host.refreshWorkspace();
    host.setStatus(`Journal replay finished: ${formatExitCodeLabel(data.report.exitCode, data.report.exitStatus)}.`);
  });

  regenBtn.onclick = () => void host.run(async () => {
    const resp = await host.api('/api/workspace/journal/regenerate', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ strictPrompts: optStrict.cb.checked, resetModelFromInitialImport: true }),
    });
    const data = await resp.json() as { report: AutomationRunReportView; journal: ProjectJournalSnapshotView };
    lastReport = data.report;
    journal = data.journal;
    runs = [data.report, ...runs.filter(r => r.runId !== data.report.runId)];
    renderRunOutput();
    renderJournal();
    await host.refreshWorkspace();
    host.setStatus(`Model regeneration finished: ${formatExitCodeLabel(data.report.exitCode, data.report.exitStatus)}.`);
  });

  jActions.append(exportBtn, replayBtn, regenBtn);
  const jList = el('div', 'm13-journal-list'); jList.id = 'm13-journal-entries';
  const jScriptDet = el('details', 'm11-json-details');
  jScriptDet.append(el('summary', undefined, 'View generated Python journal'));
  const jScriptPre = el('pre', 'm11-code'); jScriptPre.id = 'm13-journal-script-preview';
  jScriptDet.append(jScriptPre);

  journalCard.append(jHead, jActions, jList, jScriptDet);

  // =========================================================================
  // CARD 3: API & ENUM VOCABULARY INSPECTOR
  // =========================================================================
  const vocabCard = el('div', 'm11-card');
  vocabCard.append(el('strong', undefined, 'Public pmx API & Enum Vocabulary'));
  const vocabNote = el('div', 'muted'); vocabNote.id = 'm13-vocab-note';
  const vocabSearch = el('input'); vocabSearch.id = 'm13-vocab-search'; vocabSearch.placeholder = 'Filter enums (e.g. unit_system, hardening, view)…';
  vocabSearch.oninput = () => renderVocab();
  const vocabList = el('div', 'm13-vocab-list'); vocabList.id = 'm13-vocab-list';
  vocabCard.append(vocabNote, vocabSearch, vocabList);

  root.append(consoleCard, journalCard, vocabCard);
  container.replaceChildren(root);

  function renderRunOutput(): void {
    runOutput.replaceChildren();
    if (!lastReport) {
      runOutput.append(el('div', 'muted', 'Run a pmx script to see exit status (0 Ok / 3 ScriptError / 4 TimedOut / 5 PromptRefused / 7 Cancelled) and output.'));
      return;
    }
    const r = lastReport;
    const head = el('div', 'm11-run-head');
    head.append(
      el('span', exitStatusBadgeClass(r.exitCode), formatExitCodeLabel(r.exitCode, r.exitStatus)),
      el('span', 'muted', `${formatDurationLabel(r.durationMs)} · rev ${r.revisionBefore ?? '—'}→${r.revisionAfter ?? '—'}${r.readOnly ? ' · RO' : ''}`),
    );
    runOutput.append(head);

    if (r.prompts && r.prompts.length > 0) {
      for (const p of r.prompts) {
        runOutput.append(el('div', 'm11-warn-line', `[${p.caption} · ${p.buttons} · ${p.refused ? 'REFUSED' : (p.answer ?? 'OK')}] ${p.text}`));
      }
    }
    if (r.error) runOutput.append(el('div', 'm09-err', r.error));
    if (r.stdout) runOutput.append(el('pre', 'm11-code', r.stdout));
    if (r.stderr) runOutput.append(el('pre', 'm11-code m13-stderr', r.stderr));
    if (r.artifacts && r.artifacts.length > 0) {
      runOutput.append(el('div', 'm11-meta-line', `Artifacts (${r.artifacts.length}): ${r.artifacts.map(a => a.relativePath).join(', ')}`));
    }
  }

  function renderJournal(): void {
    jList.replaceChildren();
    if (!journal) {
      jSummary.textContent = '0 active';
      jScriptPre.textContent = '# Open a project to view its command journal.';
      jList.append(el('div', 'muted', 'No project open yet.'));
      return;
    }
    jSummary.textContent = journal.undoneCount > 0
      ? `${journal.activeCount} active · ${journal.undoneCount} undone`
      : `${journal.activeCount} active`;
    jScriptPre.textContent = journal.pythonScript;

    if (journal.entries.length === 0) {
      jList.append(el('div', 'muted', 'No recorded commands yet. Model edits in the UI, MCP, or Python console appear here.'));
      return;
    }

    for (const entry of journal.entries.slice(-20).reverse()) {
      const row = el('div', entry.undone ? 'm13-jrow undone' : 'm13-jrow');
      const top = el('div', 'm11-card-head');
      const badgeCls = entry.undone ? 'm11-pill' : entry.actor === 'python' ? 'm11-pill blue' : entry.actor === 'mcp' ? 'm11-pill green' : 'm11-pill warn';
      top.append(
        el('span', undefined, `#${entry.sequence} · ${entry.summary}`),
        el('span', badgeCls, entry.undone ? 'undone' : entry.actor),
      );
      row.append(top);
      if (entry.pythonCode) {
        row.append(el('code', 'm13-jcode', entry.pythonCode.split('\n')[0] ?? ''));
      }
      jList.append(row);
    }
  }

  function renderVocab(): void {
    vocabList.replaceChildren();
    if (!catalog) {
      vocabNote.textContent = 'Loading API catalog…';
      return;
    }
    vocabNote.textContent = `${catalog.methods.length} methods · ${catalog.enumVocabulary.length} canonical enums · JSON-RPC at /api/automation/rpc`;
    const filtered = filterVocabularyEntries(catalog.enumVocabulary, vocabSearch.value);
    for (const item of filtered.slice(0, 12)) {
      const box = el('div', 'm13-vocab-row');
      box.append(
        el('strong', undefined, `${item.argumentKey} (${item.enumName})`),
        el('div', 'm11-meta-line', item.values.join(' · ')),
      );
      vocabList.append(box);
    }
  }

  async function refresh(): Promise<void> {
    try {
      const vResp = await host.api('/api/automation/vocabulary');
      catalog = await vResp.json() as PythonApiCatalogView;
      renderVocab();

      if (!host.hasActiveProject()) {
        journal = null;
        runs = [];
        renderJournal();
        renderRunOutput();
        return;
      }
      const rResp = await host.api('/api/workspace/automation/runs');
      const rData = await rResp.json() as { runs: AutomationRunReportView[]; journal: ProjectJournalSnapshotView };
      runs = rData.runs ?? [];
      journal = rData.journal ?? null;
      if (!lastReport && runs.length > 0) lastReport = runs[0]!;
      renderRunOutput();
      renderJournal();
    } catch {
      // Unauthenticated or project not ready
    }
  }

  renderRunOutput();
  renderJournal();

  return {
    refresh,
    getDiagnostics: () => ({
      journalActiveCount: journal?.activeCount ?? 0,
      journalUndoneCount: journal?.undoneCount ?? 0,
      automationRunCount: runs.length,
      lastExitCode: lastReport?.exitCode ?? null,
      lastExitStatus: lastReport?.exitStatus ?? null,
      vocabCount: catalog?.enumVocabulary.length ?? 0,
    }),
  };
}
