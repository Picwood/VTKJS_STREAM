import {
  createJournalAutomationController,
  type JournalAutomationController,
} from './journalAutomationEditor';

export type MainTabId = 'codex' | 'claude' | 'api' | 'plugins' | 'mcp' | 'journal';
export type AgentTabId = 'codex' | 'claude' | 'api';

export interface PluginParameterSpecView {
  key: string;
  label: string;
  type: 'string' | 'number' | 'boolean' | 'select' | 'region' | 'material' | 'multiline';
  defaultValue?: string | null;
  description?: string | null;
  unit?: string | null;
  min?: number | null;
  max?: number | null;
  options?: string[] | null;
  required?: boolean;
}

export interface PluginWorkflowStepView {
  id: string;
  label: string;
  tool: string;
  arguments?: Record<string, unknown> | null;
  continueOnError?: boolean;
  when?: string | null;
}

export interface WorkspacePluginView {
  pluginId: string;
  ownerId: string;
  slug: string;
  name: string;
  version: string;
  description: string;
  author: string;
  category: string;
  runtime: 'declarative' | 'python_sandbox';
  permissions: string[];
  parameters: PluginParameterSpecView[];
  workflowSteps: PluginWorkflowStepView[];
  pythonScript?: string | null;
  tags: string[];
  enabled: boolean;
  pinnedProjectIds: string[];
  createdUtc: string;
  updatedUtc: string;
  lastRunUtc?: string | null;
  sourceThreadId?: string | null;
  sourceThreadTitle?: string | null;
  goalSummary?: string | null;
}

export interface PluginTemplateView {
  templateId: string;
  name: string;
  category: string;
  runtime: 'declarative' | 'python_sandbox';
  description: string;
  permissions: string[];
  tags: string[];
}

export interface PluginRunResultView {
  runId: string;
  pluginSlug: string;
  pluginName: string;
  runtime: string;
  status: string;
  startedUtc: string;
  durationMs: number;
  revisionBefore?: number | null;
  revisionAfter?: number | null;
  steps: {
    stepId: string;
    label: string;
    tool: string;
    status: string;
    durationMs: number;
    error?: string | null;
    result?: unknown;
  }[];
  logs: string[];
  outputs: Record<string, unknown>;
  error?: string | null;
}

export interface AgentConnectorView {
  clientId: string;
  name: string;
  tagline: string;
  transport: string;
  setupCommandOrSnippet: string;
  configFileName: string;
  bundleDownloadPath: string;
  includedFiles: string[];
  highlights: string[];
}

export interface ApiTokenSummaryView {
  tokenId: string;
  name: string;
  prefix: string;
  scopes: string[];
  projectId?: string | null;
  createdUtc: string;
  expiresUtc?: string | null;
  lastUsedUtc?: string | null;
}

export interface AiProviderConnectionView {
  connectionId: string;
  name: string;
  provider: string;
  baseUrl: string;
  model: string;
  hasApiKey: boolean;
  maskedApiKey?: string | null;
  isDefault: boolean;
  requireApprovalForMutations: boolean;
}

export interface AiPendingToolCallView {
  callId: string;
  toolName: string;
  description: string;
  arguments: unknown;
}

export interface AgentThreadToolTraceView {
  toolName: string;
  status: string;
  arguments?: unknown;
  result?: unknown;
  error?: string | null;
}

export interface AgentThreadMessageView {
  messageId: string;
  role: 'user' | 'assistant';
  content: string;
  createdUtc: string;
  toolTraces?: AgentThreadToolTraceView[] | null;
}

export interface AgentThreadView {
  threadId: string;
  ownerId: string;
  projectId?: string | null;
  agentTab: string;
  title: string;
  goal: string;
  messages: AgentThreadMessageView[];
  generatedPluginSlugs: string[];
  createdUtc: string;
  updatedUtc: string;
}

export interface AiChatResponseView {
  reply: string;
  provider: string;
  model: string;
  toolTraces: {
    toolName: string;
    arguments: unknown;
    status: string;
    result?: unknown;
    error?: string | null;
  }[];
  pendingApprovals: AiPendingToolCallView[];
  workspaceMutated: boolean;
  pluginsMutated: boolean;
  thread?: AgentThreadView | null;
}

export interface LocalAgentCliView {
  providerId: string;
  name: string;
  mode: 'local_cli' | 'external_mcp_only';
  status: 'available' | 'missing_binary' | 'disabled_by_policy' | 'external_mcp_only';
  canRunInWorkspace: boolean;
  version?: string | null;
  authSummary: string;
  description: string;
  installHint?: string | null;
  externalConnectorId?: string | null;
}

export interface LocalAgentStreamEventView {
  kind: 'status' | 'tool_call' | 'tool_result' | 'delta' | 'done' | 'error';
  message?: string | null;
  toolName?: string | null;
  status?: string | null;
  data?: unknown;
  finalResponse?: AiChatResponseView | null;
}

export interface CalculixLintDiagnosticView {
  severity: string;
  code: string;
  line?: number | null;
  message: string;
  recommendation?: string | null;
}

export interface CalculixLintReportView {
  valid: boolean;
  nodeCount: number;
  elementCount: number;
  estimatedDofs: number;
  elementTypes: string[];
  stepTypes: string[];
  cardCounts: Record<string, number>;
  errors: CalculixLintDiagnosticView[];
  warnings: CalculixLintDiagnosticView[];
  notes: CalculixLintDiagnosticView[];
}

export interface CalculixCardRefView {
  keyword: string;
  category: string;
  summary: string;
  syntax: string;
  commonPitfalls: string[];
  mustelemToolMapping?: string | null;
}

export interface PluginAiWorkspaceHost {
  api: (path: string, init?: RequestInit) => Promise<Response>;
  run: (task: () => Promise<void>) => Promise<void>;
  refreshWorkspace: () => Promise<void>;
  displayScene: () => Promise<void>;
  setStatus: (msg: string) => void;
  getActiveProjectId: () => string | null;
}

export interface PluginAiWorkspaceController {
  refresh: () => Promise<void>;
  selectSubTab: (tab: MainTabId) => void;
  getPlugins: () => WorkspacePluginView[];
  openPluginForRun: (slug: string) => void;
  getDiagnostics: () => {
    activeSubTab: MainTabId;
    threadCount: number;
    activeThreadId: string | null;
    pluginCount: number;
    templateCount: number;
    connectorCount: number;
    tokenCount: number;
    aiConnectionCount: number;
    localAgentCount: number;
    availableLocalAgents: string[];
    lastRunStatus: string | null;
    lastLintValid: boolean | null;
    automation: {
      journalActiveCount: number;
      journalUndoneCount: number;
      automationRunCount: number;
      lastExitCode: number | null;
      lastExitStatus: string | null;
      vocabCount: number;
    };
  };
}

/** Parses one Server-Sent Events (SSE) frame block emitted by /api/ai/local-agents/stream. */
export function parseSseEventBlock(block: string): LocalAgentStreamEventView | null {
  const dataLines: string[] = [];
  for (const rawLine of block.replace(/\r\n/g, '\n').split('\n')) {
    if (rawLine.startsWith('data:')) {
      dataLines.push(rawLine.slice(5).trimStart());
    }
  }
  if (dataLines.length === 0) return null;
  try {
    return JSON.parse(dataLines.join('\n')) as LocalAgentStreamEventView;
  } catch {
    return null;
  }
}

/** Normalizes a plugin display name into a valid lowercase slug. */
export function slugifyPluginName(name: string): string {
  const slug = name
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9_-]+/g, '-')
    .replace(/^[-_]+|[-_]+$/g, '')
    .slice(0, 62);
  return slug.length >= 2 ? slug : 'custom-plugin';
}

/** Formats an ISO timestamp into a compact relative age label for the thread list. */
export function formatRelativeAge(isoUtc: string, nowMs = Date.now()): string {
  const ts = Date.parse(isoUtc);
  if (!Number.isFinite(ts)) return '';
  const diffSec = Math.max(0, Math.floor((nowMs - ts) / 1000));
  if (diffSec < 60) return 'just now';
  const diffMin = Math.floor(diffSec / 60);
  if (diffMin < 60) return `${diffMin}m ago`;
  const diffHr = Math.floor(diffMin / 60);
  if (diffHr < 24) return `${diffHr}h ago`;
  const diffDays = Math.floor(diffHr / 24);
  return `${diffDays}d ago`;
}

/** Produces a clean portable JSON manifest for sharing a workspace plugin with teammates. */
export function buildShareablePluginJson(plugin: WorkspacePluginView): string {
  return JSON.stringify(
    {
      slug: plugin.slug,
      name: plugin.name,
      version: plugin.version,
      description: plugin.description,
      author: plugin.author,
      category: plugin.category,
      runtime: plugin.runtime,
      permissions: plugin.permissions,
      parameters: plugin.parameters,
      workflowSteps: plugin.workflowSteps,
      pythonScript: plugin.pythonScript ?? undefined,
      tags: plugin.tags,
      goalSummary: plugin.goalSummary ?? undefined,
      sourceThreadTitle: plugin.sourceThreadTitle ?? undefined,
    },
    null,
    2,
  );
}

/** Returns sensible default model and endpoint suggestions for each supported AI API provider. */
export function getAiProviderDefaults(provider: string): { model: string; baseUrl: string; keyRequired: boolean } {
  switch (provider) {
    case 'openai':
      return { model: 'gpt-5.2-codex', baseUrl: 'https://api.openai.com/v1', keyRequired: true };
    case 'anthropic':
      return { model: 'claude-sonnet-4-5', baseUrl: 'https://api.anthropic.com/v1', keyRequired: true };
    case 'gemini':
      return { model: 'gemini-2.5-pro', baseUrl: 'https://generativelanguage.googleapis.com/v1beta', keyRequired: true };
    case 'openai_compatible':
      return { model: 'qwen2.5-coder:32b', baseUrl: 'http://localhost:11434/v1', keyRequired: false };
    case 'codex_cli':
      return { model: 'default', baseUrl: 'local-cli://codex_cli', keyRequired: false };
    case 'claude_code_cli':
      return { model: 'default', baseUrl: 'local-cli://claude_code_cli', keyRequired: false };
    case 'gemini_cli':
      return { model: 'default', baseUrl: 'local-cli://gemini_cli', keyRequired: false };
    case 'mock_test':
      return { model: 'mustelem-offline-test-harness', baseUrl: 'http://localhost/mock-ai', keyRequired: false };
    default:
      return { model: 'gpt-4.1', baseUrl: 'https://api.openai.com/v1', keyRequired: true };
  }
}

/** Coerces HTML form values into typed plugin parameter JSON values matching PluginParameterSpec. */
export function collectPluginParameterValues(
  specs: readonly PluginParameterSpecView[],
  rawValues: Readonly<Record<string, string | boolean>>,
): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const spec of specs) {
    const raw = rawValues[spec.key];
    if (spec.type === 'boolean') {
      out[spec.key] = Boolean(raw);
      continue;
    }
    const text = typeof raw === 'string' ? raw.trim() : '';
    if (!text) {
      if (spec.required) throw new Error(`Parameter "${spec.label}" (${spec.key}) is required.`);
      continue;
    }
    if (spec.type === 'number') {
      const n = Number(text);
      if (!Number.isFinite(n)) throw new Error(`Parameter "${spec.label}" must be a finite number.`);
      if (spec.min !== undefined && spec.min !== null && n < spec.min)
        throw new Error(`Parameter "${spec.label}" must be >= ${spec.min}.`);
      if (spec.max !== undefined && spec.max !== null && n > spec.max)
        throw new Error(`Parameter "${spec.label}" must be <= ${spec.max}.`);
      out[spec.key] = n;
    } else {
      out[spec.key] = text;
    }
  }
  return out;
}

/** Parses JSON array text for plugin parameters or workflow steps with actionable errors. */
export function parsePluginJsonArray<T>(raw: string, label: string): T[] {
  const trimmed = raw.trim();
  if (!trimmed) return [];
  let parsed: unknown;
  try {
    parsed = JSON.parse(trimmed);
  } catch (err) {
    throw new Error(`Invalid JSON in ${label}: ${err instanceof Error ? err.message : String(err)}`);
  }
  if (!Array.isArray(parsed)) {
    throw new Error(`${label} must be a JSON array.`);
  }
  return parsed as T[];
}

function el<K extends keyof HTMLElementTagNameMap>(tag: K, className?: string, text?: string): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function mkField(labelText: string, control: HTMLElement): HTMLLabelElement {
  const lbl = el('label', 'field');
  lbl.append(document.createTextNode(labelText), control);
  return lbl;
}

/** Safely renders inline **bold** and `code` spans as pure DOM nodes (no innerHTML). */
function appendFormattedProse(target: HTMLElement, text: string): void {
  const tokenRe = /(\*\*[^*]+\*\*|`[^`]+`)/g;
  let lastIndex = 0;
  let match: RegExpExecArray | null;
  while ((match = tokenRe.exec(text)) !== null) {
    if (match.index > lastIndex) {
      target.append(document.createTextNode(text.slice(lastIndex, match.index)));
    }
    const tok = match[0];
    if (tok.startsWith('**') && tok.endsWith('**')) {
      target.append(el('strong', undefined, tok.slice(2, -2)));
    } else if (tok.startsWith('`') && tok.endsWith('`')) {
      target.append(el('code', undefined, tok.slice(1, -1)));
    }
    lastIndex = match.index + tok.length;
  }
  if (lastIndex < text.length) {
    target.append(document.createTextNode(text.slice(lastIndex)));
  }
}

function isAgentTab(tab: MainTabId): tab is AgentTabId {
  return tab === 'codex' || tab === 'claude' || tab === 'api';
}

const STARTER_GOALS: readonly [string, string][] = [
  ['Audit active CalculiX deck for errors & DOF count', 'Audit the active CalculiX model deck and summarize any errors, warnings, and DOF count.'],
  ['Create and save a reusable CalculiX audit plugin', 'Create and save a reusable CalculiX audit plugin in my workspace library.'],
  ['Diagnose solver convergence & recommend fixes', 'Diagnose the latest CalculiX solver log and recommend any fixes.'],
];

export function createPluginAiWorkspaceController(
  container: HTMLElement,
  host: PluginAiWorkspaceHost,
): PluginAiWorkspaceController {
  let activeTab: MainTabId = 'codex';
  let threads: AgentThreadView[] = [];
  const activeThreadByTab: Record<AgentTabId, string | null> = { codex: null, claude: null, api: null };
  let threadDrawerOpen = false;
  let promoteSheetOpen = false;
  let apiConfigOpen = false;

  let plugins: WorkspacePluginView[] = [];
  let templates: PluginTemplateView[] = [];
  let connectors: AgentConnectorView[] = [];
  let mcpMeta = { mcpUrl: '', protocolVersion: '', toolCount: 0 };
  let tokens: ApiTokenSummaryView[] = [];
  let newlyIssuedToken: string | null = null;
  let aiConnections: AiProviderConnectionView[] = [];
  let selectedApiConnId: string | null = null;
  let localAgents: LocalAgentCliView[] = [];
  let supportedAiProviders: string[] = ['openai', 'anthropic', 'gemini', 'openai_compatible'];

  let cliAllowEdits = true;
  let apiAskBeforeEdits = true;
  let liveStreamMsg: { role: 'assistant'; content: string; traces: AgentThreadToolTraceView[] } | null = null;
  let livePendingUserPrompt: string | null = null;
  let liveStreamStatus: string | null = null;
  let pendingApprovals: AiPendingToolCallView[] = [];
  let pendingApprovalThreadId: string | null = null;
  let pendingApprovalConnId: string | null = null;

  let activePluginForRun: WorkspacePluginView | null = null;
  let lastRun: PluginRunResultView | null = null;
  let lastLint: CalculixLintReportView | null = null;
  let cardRefs: CalculixCardRefView[] = [];

  // =========================================================================
  // ROOT & TOP VS CODE AGENT TAB BAR
  // =========================================================================
  const root = el('div', 'm11-root');
  const tabBar = el('div', 'm11-agent-tabs');
  tabBar.setAttribute('role', 'tablist');

  const dotCodex = el('span', 'm11-tab-dot');
  const dotClaude = el('span', 'm11-tab-dot');
  const dotApi = el('span', 'm11-tab-dot');
  const pluginsCountPill = el('span', 'm11-tab-count', '0');
  pluginsCountPill.hidden = true;

  function makeTab(id: MainTabId, label: string, prefix?: HTMLElement, suffix?: HTMLElement): HTMLButtonElement {
    const b = el('button', 'm11-tab');
    b.type = 'button';
    b.id = `m11-tab-${id}`;
    b.setAttribute('role', 'tab');
    if (prefix) b.append(prefix);
    b.append(document.createTextNode(label));
    if (suffix) b.append(suffix);
    b.onclick = () => selectSubTab(id);
    return b;
  }

  const tabButtons: Record<MainTabId, HTMLButtonElement> = {
    codex: makeTab('codex', 'Codex', dotCodex),
    claude: makeTab('claude', 'Claude', dotClaude),
    api: makeTab('api', 'AI API', dotApi),
    plugins: makeTab('plugins', 'Plugins', undefined, pluginsCountPill),
    mcp: makeTab('mcp', 'MCP'),
    journal: makeTab('journal', 'Python'),
  };
  tabButtons.journal.title = 'Python API Console (pmx) & Command Journal';
  tabBar.append(
    tabButtons.codex,
    tabButtons.claude,
    tabButtons.api,
    el('span', 'm11-tab-sep'),
    tabButtons.plugins,
    tabButtons.mcp,
    tabButtons.journal,
  );

  // =========================================================================
  // PANE A: UNIFIED VS CODE AGENT WORKSPACE (CODEX / CLAUDE / AI API)
  // =========================================================================
  const agentView = el('div', 'm11-agent-view'); agentView.id = 'm11-agent-view';

  // Single clean thread bar
  const threadBar = el('div', 'm11-thread-bar');
  const threadPickerBtn = el('button', 'm11-thread-picker'); threadPickerBtn.type = 'button'; threadPickerBtn.id = 'm11-thread-picker';
  const threadPickerTitle = el('span', 'm11-thread-picker-title', 'New thread');
  const threadPickerCaret = el('span', 'm11-thread-picker-caret', '▾');
  threadPickerBtn.append(threadPickerTitle, threadPickerCaret);
  threadPickerBtn.onclick = () => {
    threadDrawerOpen = !threadDrawerOpen;
    if (threadDrawerOpen) { promoteSheetOpen = false; apiConfigOpen = false; }
    renderAgentWorkspace();
  };

  const newThreadBtn = el('button', 'm11-icon-btn', '+ New'); newThreadBtn.type = 'button'; newThreadBtn.id = 'm11-new-thread';
  newThreadBtn.title = 'Start a new thread';
  newThreadBtn.onclick = () => {
    if (!isAgentTab(activeTab)) return;
    activeThreadByTab[activeTab] = null;
    pendingApprovals = [];
    pendingApprovalThreadId = null;
    threadDrawerOpen = false;
    promoteSheetOpen = false;
    renderAgentWorkspace();
    promptInput.focus();
  };

  const promoteOpenBtn = el('button', 'm11-icon-btn accent', 'Save plugin'); promoteOpenBtn.type = 'button'; promoteOpenBtn.id = 'm11-promote-open';
  promoteOpenBtn.title = 'Save this thread as a reusable, shareable plugin';
  promoteOpenBtn.onclick = () => {
    const active = getCurrentThread();
    if (!active) return;
    promoteSheetOpen = !promoteSheetOpen;
    if (promoteSheetOpen) {
      threadDrawerOpen = false;
      apiConfigOpen = false;
      promoteNameInput.value = active.title === 'New thread' ? 'Engineering Workflow' : active.title;
      promoteDescInput.value = active.goal || '';
    }
    renderAgentWorkspace();
  };

  const apiConfigBtn = el('button', 'm11-icon-btn', '⚙ API'); apiConfigBtn.type = 'button'; apiConfigBtn.id = 'm11-api-config-toggle';
  apiConfigBtn.title = 'Configure AI API provider & key';
  apiConfigBtn.onclick = () => {
    apiConfigOpen = !apiConfigOpen;
    if (apiConfigOpen) { threadDrawerOpen = false; promoteSheetOpen = false; }
    renderAgentWorkspace();
  };

  threadBar.append(threadPickerBtn, newThreadBtn, promoteOpenBtn, apiConfigBtn);

  // Collapsible Drawer 1: Thread History Switcher
  const threadDrawer = el('div', 'm11-drawer-panel'); threadDrawer.id = 'm11-thread-drawer'; threadDrawer.hidden = true;
  const threadDrawerHead = el('div', 'm11-drawer-head');
  const threadDrawerLabel = el('span', undefined, 'Threads');
  const threadDrawerClose = el('button', 'm09-chip-btn', 'Done'); threadDrawerClose.type = 'button';
  threadDrawerClose.onclick = () => { threadDrawerOpen = false; renderAgentWorkspace(); };
  threadDrawerHead.append(threadDrawerLabel, threadDrawerClose);
  const threadListEl = el('div', 'm11-thread-list'); threadListEl.id = 'm11-thread-list';
  threadDrawer.append(threadDrawerHead, threadListEl);

  // Collapsible Drawer 2: Promote Thread -> Reusable Plugin
  const promoteSheet = el('div', 'm11-drawer-panel'); promoteSheet.id = 'm11-promote-sheet'; promoteSheet.hidden = true;
  const promoteHead = el('div', 'm11-drawer-head');
  promoteHead.append(el('span', undefined, 'Save thread as reusable plugin'));
  const promoteCloseBtn = el('button', 'm09-chip-btn', 'Cancel'); promoteCloseBtn.type = 'button';
  promoteCloseBtn.onclick = () => { promoteSheetOpen = false; renderAgentWorkspace(); };
  promoteHead.append(promoteCloseBtn);
  const promoteHint = el('div', 'muted', 'Captures this thread’s goal and tool steps so you can re-run or share (.zip) it anytime.');
  const promoteForm = el('form', 'm11-compact-form'); promoteForm.id = 'm11-promote-form';
  const promoteNameInput = el('input'); promoteNameInput.id = 'm11-promote-name'; promoteNameInput.required = true; promoteNameInput.placeholder = 'e.g. Shell Laminate QA Audit';
  const promoteDescInput = el('input'); promoteDescInput.id = 'm11-promote-desc'; promoteDescInput.placeholder = 'Engineering goal for teammates reusing this plugin';
  const promoteStepPreview = el('div', 'm11-meta-line'); promoteStepPreview.id = 'm11-promote-preview';
  const promoteSubmitBtn = el('button', 'm09-btn primary', 'Save to Plugins'); promoteSubmitBtn.type = 'submit'; promoteSubmitBtn.id = 'm11-promote-submit';
  promoteForm.append(mkField('Plugin name', promoteNameInput), mkField('Goal / description', promoteDescInput), promoteStepPreview, promoteSubmitBtn);
  promoteSheet.append(promoteHead, promoteHint, promoteForm);

  promoteForm.onsubmit = (e) => {
    e.preventDefault();
    const active = getCurrentThread();
    if (!active) return;
    void host.run(async () => {
      const resp = await host.api(`/api/ai/threads/${active.threadId}/promote-plugin`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          name: promoteNameInput.value.trim(),
          description: promoteDescInput.value.trim() || null,
          pinToActiveProject: true,
        }),
      });
      const data = await resp.json() as {
        plugin: WorkspacePluginView;
        thread: AgentThreadView;
        plugins: WorkspacePluginView[];
        threads: AgentThreadView[];
      };
      plugins = data.plugins;
      threads = data.threads;
      promoteSheetOpen = false;
      renderTabStatus();
      renderAgentWorkspace();
      renderPlugins();
      host.setStatus(`Saved reusable plugin "${data.plugin.name}" from thread "${active.title}".`);
    });
  };

  // Collapsible Drawer 3: BYOK AI API Provider Configuration (only on AI API tab)
  const apiConfigDrawer = el('div', 'm11-drawer-panel'); apiConfigDrawer.id = 'm11-api-config-drawer'; apiConfigDrawer.hidden = true;
  const apiConfigHead = el('div', 'm11-drawer-head');
  apiConfigHead.append(el('span', undefined, 'AI API Provider (BYOK)'));
  const apiConfigClose = el('button', 'm09-chip-btn', 'Done'); apiConfigClose.type = 'button';
  apiConfigClose.onclick = () => { apiConfigOpen = false; renderAgentWorkspace(); };
  apiConfigHead.append(apiConfigClose);

  const apiConnList = el('div', 'm09-list'); apiConnList.id = 'm11-ai-conn-list';
  const apiConnForm = el('form', 'm11-compact-form'); apiConnForm.id = 'm11-ai-conn-form';
  const aiName = el('input'); aiName.id = 'm11-ai-name'; aiName.value = 'Primary AI'; aiName.required = true;
  const aiProvider = el('select'); aiProvider.id = 'm11-ai-provider';
  const aiModel = el('input'); aiModel.id = 'm11-ai-model'; aiModel.required = true;
  const aiBaseUrl = el('input'); aiBaseUrl.id = 'm11-ai-baseurl';
  const aiKey = el('input'); aiKey.id = 'm11-ai-key'; aiKey.type = 'password'; aiKey.placeholder = 'API key (AES-256-GCM encrypted)';
  const aiConnBtn = el('button', 'm09-btn primary', 'Save connection'); aiConnBtn.type = 'submit'; aiConnBtn.id = 'm11-ai-conn-submit';

  const applyProviderDefaults = () => {
    const def = getAiProviderDefaults(aiProvider.value);
    aiModel.value = def.model;
    aiBaseUrl.value = def.baseUrl;
    aiKey.placeholder = def.keyRequired ? 'API key (required, encrypted at rest)' : 'Optional for localhost / test provider';
  };
  aiProvider.onchange = applyProviderDefaults;

  const aiRow1 = el('div', 'numeric-pair'); aiRow1.append(mkField('Label', aiName), mkField('Provider', aiProvider));
  const aiRow2 = el('div', 'numeric-pair'); aiRow2.append(mkField('Model', aiModel), mkField('Base URL', aiBaseUrl));
  apiConnForm.append(aiRow1, aiRow2, mkField('API Key', aiKey), aiConnBtn);
  apiConfigDrawer.append(apiConfigHead, apiConnList, apiConnForm);

  apiConnForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const resp = await host.api('/api/ai/connections', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          name: aiName.value.trim(),
          provider: aiProvider.value,
          baseUrl: aiBaseUrl.value.trim(),
          model: aiModel.value.trim(),
          apiKey: aiKey.value.trim() || null,
          isDefault: true,
          requireApprovalForMutations: apiAskBeforeEdits,
        }),
      });
      const data = await resp.json() as { connection: AiProviderConnectionView; connections: AiProviderConnectionView[] };
      aiConnections = data.connections;
      selectedApiConnId = data.connection.connectionId;
      aiKey.value = '';
      apiConfigOpen = false; // Auto-collapse so the conversation view stays spotless
      renderTabStatus();
      renderApiConfig();
      renderAgentWorkspace();
      host.setStatus(`Connected ${data.connection.name} (${data.connection.model}).`);
    });
  };

  // Main Scrollable Conversation Feed
  const threadFeed = el('div', 'm11-thread-feed'); threadFeed.id = 'm11-thread-feed';

  // Docked VS Code Prompt Composer
  const composerWrap = el('div', 'm11-composer-wrap');
  const composerForm = el('form', 'm11-composer'); composerForm.id = 'm11-composer-form';
  const promptInput = el('textarea'); promptInput.id = 'm11-prompt-input'; promptInput.rows = 2;
  promptInput.placeholder = 'Ask about your model, deck, or workflow… (Enter to send)';
  promptInput.onkeydown = (e) => {
    if (e.key === 'Enter' && !e.shiftKey) {
      e.preventDefault();
      composerForm.requestSubmit();
    }
  };

  const composerBar = el('div', 'm11-composer-bar');
  const composerLeft = el('div', 'm11-composer-left');
  const modeToggleBtn = el('button', 'm11-mode-pill on', 'Allow edits'); modeToggleBtn.type = 'button'; modeToggleBtn.id = 'm11-mode-toggle';
  modeToggleBtn.onclick = () => {
    if (activeTab === 'api') apiAskBeforeEdits = !apiAskBeforeEdits;
    else cliAllowEdits = !cliAllowEdits;
    renderComposerChrome();
  };
  const modelPillBtn = el('button', 'm11-model-pill', ''); modelPillBtn.type = 'button'; modelPillBtn.id = 'm11-model-pill';
  modelPillBtn.onclick = () => {
    if (activeTab === 'api') {
      apiConfigOpen = !apiConfigOpen;
      threadDrawerOpen = false;
      promoteSheetOpen = false;
      renderAgentWorkspace();
    }
  };
  composerLeft.append(modeToggleBtn, modelPillBtn);

  const sendBtn = el('button', 'primary m11-send-btn', 'Send'); sendBtn.type = 'submit'; sendBtn.id = 'm11-send-btn';
  composerBar.append(composerLeft, sendBtn);
  composerForm.append(promptInput, composerBar);
  composerWrap.append(composerForm);

  agentView.append(threadBar, threadDrawer, promoteSheet, apiConfigDrawer, threadFeed, composerWrap);

  composerForm.onsubmit = (e) => {
    e.preventDefault();
    if (!isAgentTab(activeTab)) return;
    const tab = activeTab;
    const prompt = promptInput.value.trim();
    if (!prompt) return;

    if (tab === 'api' && aiConnections.length === 0) {
      apiConfigOpen = true;
      renderAgentWorkspace();
      host.setStatus('Add an AI API connection first (OpenAI, Claude, Gemini, or local Ollama).');
      return;
    }

    void host.run(async () => {
      const thread = await ensureActiveThread(tab);
      const history = thread.messages.slice(-10).map(m => ({ role: m.role, content: m.content }));
      promptInput.value = '';
      pendingApprovals = [];
      pendingApprovalThreadId = null;

      if (tab === 'codex' || tab === 'claude') {
        const providerId = tab === 'codex' ? 'codex_cli' : 'claude_code_cli';
        livePendingUserPrompt = prompt;
        liveStreamMsg = { role: 'assistant', content: '', traces: [] };
        liveStreamStatus = `Connecting ${tab === 'codex' ? 'Codex' : 'Claude Code'} to Mustelem MCP…`;
        renderAgentWorkspace();
        scrollFeedToBottom();

        const resp = await host.api('/api/ai/local-agents/stream', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            providerId,
            prompt,
            allowMutations: cliAllowEdits,
            allowSolver: cliAllowEdits,
            history,
            threadId: thread.threadId,
          }),
        });

        let finalResp: AiChatResponseView | null = null;
        let streamError: string | null = null;
        const reader = resp.body?.getReader();
        if (reader) {
          const decoder = new TextDecoder();
          let buffer = '';
          while (true) {
            const { value, done } = await reader.read();
            if (done) break;
            buffer += decoder.decode(value, { stream: true });
            const blocks = buffer.split('\n\n');
            buffer = blocks.pop() ?? '';
            for (const block of blocks) {
              const ev = parseSseEventBlock(block);
              if (!ev) continue;
              if (ev.kind === 'status' && ev.message) {
                liveStreamStatus = ev.message;
                renderAgentWorkspace();
              } else if ((ev.kind === 'tool_call' || ev.kind === 'tool_result') && ev.toolName) {
                liveStreamStatus = ev.message ?? `Running ${ev.toolName}…`;
                liveStreamMsg.traces.push({
                  toolName: ev.toolName,
                  arguments: ev.data ?? {},
                  status: ev.status ?? 'executed',
                });
                renderAgentWorkspace();
                scrollFeedToBottom();
              } else if (ev.kind === 'delta' && ev.message) {
                liveStreamMsg.content = liveStreamMsg.content ? `${liveStreamMsg.content}\n\n${ev.message}` : ev.message;
                renderAgentWorkspace();
                scrollFeedToBottom();
              } else if (ev.kind === 'done' && ev.finalResponse) {
                finalResp = ev.finalResponse;
              } else if (ev.kind === 'error' && ev.message) {
                streamError = ev.message;
              }
            }
          }
        }

        liveStreamStatus = null;
        livePendingUserPrompt = null;
        liveStreamMsg = null;

        if (streamError) {
          renderAgentWorkspace();
          throw new Error(streamError);
        }
        if (finalResp) {
          if (finalResp.thread) upsertLocalThread(finalResp.thread);
          if (finalResp.pluginsMutated) await refreshPluginsOnly();
          if (finalResp.workspaceMutated) {
            await host.refreshWorkspace();
            await host.displayScene();
          }
          renderTabStatus();
          renderAgentWorkspace();
          scrollFeedToBottom();
          host.setStatus(`${tab === 'codex' ? 'Codex' : 'Claude'} finished (${finalResp.toolTraces.length} MCP tool call(s)).`);
        }
        return;
      }

      // BYOK AI API path
      const conn = resolveActiveApiConnection();
      if (!conn) {
        apiConfigOpen = true;
        renderAgentWorkspace();
        throw new Error('Select or add an AI API connection first.');
      }
      livePendingUserPrompt = prompt;
      liveStreamStatus = `Thinking (${conn.model})…`;
      renderAgentWorkspace();
      scrollFeedToBottom();

      try {
        const resp = await host.api('/api/ai/chat', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            connectionId: conn.connectionId,
            prompt,
            history,
            requireApprovalForMutations: apiAskBeforeEdits,
            threadId: thread.threadId,
          }),
        });
        const data = await resp.json() as AiChatResponseView;
        if (data.thread) upsertLocalThread(data.thread);
        pendingApprovals = data.pendingApprovals ?? [];
        pendingApprovalThreadId = pendingApprovals.length > 0 ? thread.threadId : null;
        pendingApprovalConnId = conn.connectionId;
        if (data.pluginsMutated) await refreshPluginsOnly();
        if (data.workspaceMutated) {
          await host.refreshWorkspace();
          await host.displayScene();
        }
        host.setStatus(
          pendingApprovals.length > 0
            ? `${pendingApprovals.length} proposed modification(s) ready to accept.`
            : `${conn.name} responded (${data.toolTraces.length} tool call(s)).`,
        );
      } finally {
        livePendingUserPrompt = null;
        liveStreamStatus = null;
        renderTabStatus();
        renderAgentWorkspace();
        scrollFeedToBottom();
      }
    });
  };

  // =========================================================================
  // PANE B: PLUGINS LIBRARY (SECOND-CLASS: REUSE & SHARE THREAD OUTCOMES)
  // =========================================================================
  const panePlugins = el('div', 'm11-scroll-pane'); panePlugins.id = 'm11-pane-plugins'; panePlugins.hidden = true;

  const pluginsTopBar = el('div', 'm11-pane-head');
  pluginsTopBar.append(el('h3', undefined, 'Reusable Plugins'));
  const importLabel = el('label', 'm11-icon-btn m11-import-label', '+ Import .zip');
  const importInput = el('input'); importInput.type = 'file'; importInput.accept = '.zip'; importInput.id = 'm11-plugin-import';
  importInput.style.display = 'none';
  importLabel.append(importInput);
  pluginsTopBar.append(importLabel);

  importInput.onchange = () => {
    const file = importInput.files?.[0];
    if (!file) return;
    void host.run(async () => {
      const resp = await host.api('/api/plugins/import', {
        method: 'POST',
        headers: { 'Content-Type': 'application/zip' },
        body: await file.arrayBuffer(),
      });
      const data = await resp.json() as { plugin: WorkspacePluginView; plugins: WorkspacePluginView[] };
      plugins = data.plugins;
      renderTabStatus();
      renderPlugins();
      host.setStatus(`Imported shared plugin "${data.plugin.name}" (${data.plugin.slug}).`);
      importInput.value = '';
    });
  };

  // Focused Plugin Runner Card (hidden until user clicks Run)
  const runnerCard = el('div', 'm11-card'); runnerCard.id = 'm11-runner-card'; runnerCard.hidden = true;
  const runnerHead = el('div', 'm11-card-head');
  const runnerTitle = el('strong', undefined, 'Run Plugin'); runnerTitle.id = 'm11-runner-title';
  const runnerCloseBtn = el('button', 'm09-chip-btn', 'Close'); runnerCloseBtn.type = 'button';
  runnerCloseBtn.onclick = () => { activePluginForRun = null; renderPlugins(); renderRunner(); };
  runnerHead.append(runnerTitle, runnerCloseBtn);
  const runnerMeta = el('div', 'muted'); runnerMeta.id = 'm11-runner-meta';
  const runnerForm = el('form', 'm11-compact-form'); runnerForm.id = 'm11-runner-form';
  const runnerFields = el('div', 'm11-compact-form'); runnerFields.id = 'm11-runner-fields';
  const runnerBtn = el('button', 'm09-btn primary', 'Run plugin'); runnerBtn.type = 'submit'; runnerBtn.id = 'm11-runner-submit';
  runnerForm.append(runnerFields, runnerBtn);
  const runnerOutput = el('div', 'm11-run-output'); runnerOutput.id = 'm11-runner-output';
  runnerCard.append(runnerHead, runnerMeta, runnerForm, runnerOutput);

  runnerForm.onsubmit = (e) => {
    e.preventDefault();
    if (!activePluginForRun) return;
    const target = activePluginForRun;
    void host.run(async () => {
      const rawVals: Record<string, string | boolean> = {};
      for (const spec of target.parameters) {
        const input = runnerFields.querySelector<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>(`[data-param-key="${spec.key}"]`);
        if (!input) continue;
        rawVals[spec.key] = input instanceof HTMLInputElement && input.type === 'checkbox' ? input.checked : input.value;
      }
      const params = collectPluginParameterValues(target.parameters, rawVals);
      const resp = await host.api(`/api/plugins/${encodeURIComponent(target.slug)}/run`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ parameters: params }),
      });
      const data = await resp.json() as { run: PluginRunResultView; plugins: WorkspacePluginView[] };
      lastRun = data.run;
      plugins = data.plugins;
      renderPlugins();
      renderRunResult();
      if (data.run.revisionAfter !== data.run.revisionBefore) {
        await host.refreshWorkspace();
        await host.displayScene();
      }
      host.setStatus(`Plugin "${target.name}" ${data.run.status} in ${data.run.durationMs} ms.`);
    });
  };

  const pluginsList = el('div', 'm09-list'); pluginsList.id = 'm11-plugins-list';

  // Collapsed Starter Templates (secondary)
  const templatesDetails = el('details', 'm09-card'); templatesDetails.id = 'm11-templates-card';
  templatesDetails.append(el('summary', 'm09-card-summary', 'Starter templates (1-click install)'));
  const templatesBody = el('div', 'm09-card-body');
  const templatesList = el('div', 'm09-list'); templatesList.id = 'm11-templates-list';
  templatesBody.append(templatesList);
  templatesDetails.append(templatesBody);

  // Collapsed Manual Plugin Studio (advanced)
  const studioDetails = el('details', 'm09-card'); studioDetails.id = 'm11-studio-card';
  studioDetails.append(el('summary', 'm09-card-summary', 'Advanced: manual plugin editor'));
  const studioBody = el('div', 'm09-card-body');
  const studioForm = el('form', 'm11-compact-form'); studioForm.id = 'm11-studio-form';

  const stName = el('input'); stName.id = 'm11-st-name'; stName.placeholder = 'e.g. Flange Bolt Margin Check'; stName.required = true;
  const stSlug = el('input'); stSlug.id = 'm11-st-slug'; stSlug.placeholder = 'flange-bolt-check'; stSlug.required = true;
  stName.oninput = () => { if (!stSlug.dataset.manual) stSlug.value = slugifyPluginName(stName.value); };
  stSlug.oninput = () => { stSlug.dataset.manual = '1'; };

  const stCat = el('select'); stCat.id = 'm11-st-category';
  for (const c of ['workflow', 'calculix', 'postprocess', 'experimental']) stCat.append(new Option(c, c));
  const stRuntime = el('select'); stRuntime.id = 'm11-st-runtime';
  stRuntime.append(new Option('Declarative workflow (JSON)', 'declarative'), new Option('Sandboxed Python SDK', 'python_sandbox'));
  const stDesc = el('input'); stDesc.id = 'm11-st-desc'; stDesc.placeholder = 'What this plugin automates...';

  const permBox = el('div', 'm11-perm-grid');
  const permChecks: Record<string, HTMLInputElement> = {};
  for (const p of ['read_model', 'mutate_model', 'run_solver', 'read_results']) {
    const chk = el('input'); chk.type = 'checkbox'; chk.id = `m11-perm-${p}`; chk.checked = p === 'read_model';
    permChecks[p] = chk;
    const lbl = el('label', 'm10-check-inline'); lbl.append(chk, document.createTextNode(p));
    permBox.append(lbl);
  }
  const stPin = el('input'); stPin.type = 'checkbox'; stPin.id = 'm11-st-pin'; stPin.checked = true;
  const stPinLbl = el('label', 'm10-check-inline'); stPinLbl.append(stPin, document.createTextNode('Pin to active project'));

  const stParams = el('textarea'); stParams.id = 'm11-st-params'; stParams.rows = 3;
  stParams.value = JSON.stringify([{ key: 'label', label: 'Run label', type: 'string', defaultValue: 'Quick audit', required: false }], null, 2);

  const stStepsWrap = el('div'); stStepsWrap.id = 'm11-st-steps-wrap';
  const stSteps = el('textarea'); stSteps.id = 'm11-st-steps'; stSteps.rows = 4;
  stSteps.value = JSON.stringify([
    { id: 'summary', label: 'Inspect workspace', tool: 'workspace_get_summary', arguments: {} },
    { id: 'lint', label: 'Lint CalculiX deck', tool: 'calculix_lint_deck', arguments: { useActiveModel: true } },
  ], null, 2);
  stStepsWrap.append(mkField('Workflow steps (JSON)', stSteps));

  const stPyWrap = el('div'); stPyWrap.id = 'm11-st-py-wrap'; stPyWrap.hidden = true;
  const stPy = el('textarea'); stPy.id = 'm11-st-python'; stPy.rows = 6;
  stPy.value = [
    '# Sandboxed Python plugin using the built-in `mustelem` bridge',
    'lint = mustelem.lint_inp()',
    'mustelem.log(f"Nodes={lint[\'nodeCount\']}, EstDOFs={lint[\'estimatedDofs\']}, Valid={lint[\'valid\']}")',
    'mustelem.set_output("valid", lint["valid"])',
  ].join('\n');
  stPyWrap.append(mkField('Python SDK script (sandboxed)', stPy));

  const syncRuntimeUi = () => {
    const isPy = stRuntime.value === 'python_sandbox';
    stStepsWrap.hidden = isPy;
    stPyWrap.hidden = !isPy;
  };
  stRuntime.onchange = syncRuntimeUi;

  const stSaveBtn = el('button', 'm09-btn primary', 'Save plugin'); stSaveBtn.type = 'submit'; stSaveBtn.id = 'm11-st-submit';
  const row1 = el('div', 'numeric-pair'); row1.append(mkField('Name', stName), mkField('Slug', stSlug));
  const row2 = el('div', 'numeric-pair'); row2.append(mkField('Category', stCat), mkField('Runtime', stRuntime));
  studioForm.append(
    row1, row2, mkField('Description', stDesc),
    el('div', 'm09-mini-label', 'Permissions'), permBox, stPinLbl,
    mkField('Parameters (JSON)', stParams), stStepsWrap, stPyWrap, stSaveBtn,
  );
  studioBody.append(studioForm);
  studioDetails.append(studioBody);

  studioForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const permissions = Object.entries(permChecks).filter(([, c]) => c.checked).map(([k]) => k);
      const parameters = parsePluginJsonArray<PluginParameterSpecView>(stParams.value, 'Parameters');
      const isPy = stRuntime.value === 'python_sandbox';
      const workflowSteps = isPy ? [] : parsePluginJsonArray<PluginWorkflowStepView>(stSteps.value, 'Workflow steps');
      const resp = await host.api('/api/plugins', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          pinToActiveProject: stPin.checked,
          plugin: {
            slug: stSlug.value.trim().toLowerCase(),
            name: stName.value.trim(),
            version: '1.0.0',
            description: stDesc.value.trim(),
            author: 'Workspace User',
            category: stCat.value,
            runtime: stRuntime.value,
            permissions: permissions.length > 0 ? permissions : ['read_model'],
            parameters,
            workflowSteps,
            pythonScript: isPy ? stPy.value : null,
            tags: [stCat.value, isPy ? 'python' : 'workflow'],
            enabled: true,
          },
        }),
      });
      const data = await resp.json() as { plugin: WorkspacePluginView; plugins: WorkspacePluginView[] };
      plugins = data.plugins;
      activePluginForRun = data.plugin;
      studioDetails.open = false;
      renderTabStatus();
      renderPlugins();
      renderRunner();
      host.setStatus(`Saved plugin "${data.plugin.name}".`);
    });
  };

  panePlugins.append(pluginsTopBar, runnerCard, pluginsList, templatesDetails, studioDetails);

  // =========================================================================
  // PANE C: MCP CONNECTORS (ANTIGRAVITY / CURSOR / VS CODE) & CALCULIX LINT
  // =========================================================================
  const paneMcp = el('div', 'm11-scroll-pane'); paneMcp.id = 'm11-pane-mcp'; paneMcp.hidden = true;

  // Compact CalculiX Deck Pre-Flight Card
  const lintCard = el('div', 'm11-card'); lintCard.id = 'm11-ccx-lint-card';
  const lintHead = el('div', 'm11-card-head');
  lintHead.append(el('strong', undefined, 'CalculiX Pre-Flight Check'));
  const lintActiveBtn = el('button', 'm09-chip-btn primary', 'Lint active deck'); lintActiveBtn.type = 'button'; lintActiveBtn.id = 'm11-ccx-lint-active';
  lintHead.append(lintActiveBtn);
  const lintOut = el('div', 'm11-lint-output'); lintOut.id = 'm11-ccx-lint-output';
  const refDetails = el('details', 'm11-json-details'); refDetails.id = 'm11-ccx-ref-card';
  refDetails.append(el('summary', undefined, 'CalculiX keyword reference'));
  const refSearch = el('input'); refSearch.id = 'm11-ccx-ref-search'; refSearch.placeholder = 'Filter keywords (e.g. SHELL, ELASTIC)...';
  refSearch.style.marginTop = '6px';
  const refList = el('div', 'm09-list'); refList.id = 'm11-ccx-ref-list'; refList.style.marginTop = '6px';
  refSearch.oninput = () => renderCardRefs();
  refDetails.append(refSearch, refList);
  lintCard.append(lintHead, lintOut, refDetails);

  lintActiveBtn.onclick = () => void host.run(async () => {
    const resp = await host.api('/api/calculix/lint', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ useActiveModel: true }),
    });
    const data = await resp.json() as { report: CalculixLintReportView };
    lastLint = data.report;
    renderLintReport();
    host.setStatus(`CalculiX lint: ${data.report.valid ? 'VALID' : `${data.report.errors.length} error(s)`}, ~${data.report.estimatedDofs} DOFs.`);
  });

  // External MCP Server & IDE Connectors
  const mcpBanner = el('div', 'm11-mcp-banner'); mcpBanner.id = 'm11-mcp-banner';

  const tokenCard = el('details', 'm09-card'); tokenCard.id = 'm11-tokens-card';
  tokenCard.append(el('summary', 'm09-card-summary', 'Scoped API Tokens (PATs for external IDEs)'));
  const tokenBody = el('div', 'm09-card-body');
  const issuedBanner = el('div', 'm11-token-issued'); issuedBanner.id = 'm11-token-issued'; issuedBanner.hidden = true;
  const tokenList = el('div', 'm09-list'); tokenList.id = 'm11-tokens-list';
  const tokenForm = el('form', 'm11-compact-form'); tokenForm.id = 'm11-token-form';
  const tokName = el('input'); tokName.id = 'm11-tok-name'; tokName.value = 'Antigravity / IDE'; tokName.required = true;
  const scopeRow = el('div', 'm11-perm-grid');
  const scopeChecks: Record<string, HTMLInputElement> = {};
  for (const s of ['read', 'write', 'solve', 'plugins']) {
    const chk = el('input'); chk.type = 'checkbox'; chk.id = `m11-scope-${s}`; chk.checked = true;
    scopeChecks[s] = chk;
    const lbl = el('label', 'm10-check-inline'); lbl.append(chk, document.createTextNode(s));
    scopeRow.append(lbl);
  }
  const tokPin = el('input'); tokPin.type = 'checkbox'; tokPin.id = 'm11-tok-pin';
  const tokPinLbl = el('label', 'm10-check-inline'); tokPinLbl.append(tokPin, document.createTextNode('Pin token to active project'));
  const tokBtn = el('button', 'm09-btn primary', 'Generate API token'); tokBtn.type = 'submit'; tokBtn.id = 'm11-tok-submit';
  tokenForm.append(mkField('Token label', tokName), scopeRow, tokPinLbl, tokBtn);
  tokenBody.append(issuedBanner, tokenList, tokenForm);
  tokenCard.append(tokenBody);

  tokenForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const scopes = Object.entries(scopeChecks).filter(([, c]) => c.checked).map(([k]) => k);
      const resp = await host.api('/api/integrations/tokens', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          name: tokName.value.trim(),
          scopes: scopes.length ? scopes : ['read'],
          pinToActiveProject: tokPin.checked,
          expiresInDays: 90,
        }),
      });
      const data = await resp.json() as { issued: { token: string; summary: ApiTokenSummaryView }; tokens: ApiTokenSummaryView[] };
      newlyIssuedToken = data.issued.token;
      tokens = data.tokens;
      renderTokens();
      host.setStatus(`Issued API token "${data.issued.summary.name}". Copy it now — shown once.`);
    });
  };

  const connectorsList = el('div', 'm11-connectors-list'); connectorsList.id = 'm11-connectors-list';
  paneMcp.append(lintCard, mcpBanner, tokenCard, connectorsList);

  // =========================================================================
  // PANE D: PYTHON AUTOMATION CONSOLE, COMMAND JOURNAL & VOCABULARY (M13)
  // =========================================================================
  const paneJournal = el('div', 'm11-pane'); paneJournal.id = 'm11-pane-journal'; paneJournal.hidden = true;
  const journalController: JournalAutomationController = createJournalAutomationController(paneJournal, {
    api: host.api,
    run: host.run,
    refreshWorkspace: host.refreshWorkspace,
    setStatus: host.setStatus,
    hasActiveProject: () => Boolean(host.getActiveProjectId()),
  });

  root.append(tabBar, agentView, panePlugins, paneMcp, paneJournal);
  container.replaceChildren(root);

  // =========================================================================
  // HELPERS
  // =========================================================================

  function selectSubTab(tab: MainTabId): void {
    activeTab = tab;
    threadDrawerOpen = false;
    promoteSheetOpen = false;
    apiConfigOpen = tab === 'api' && aiConnections.length === 0;

    agentView.hidden = !isAgentTab(tab);
    panePlugins.hidden = tab !== 'plugins';
    paneMcp.hidden = tab !== 'mcp';
    paneJournal.hidden = tab !== 'journal';

    for (const [k, btn] of Object.entries(tabButtons)) {
      const isAct = k === tab;
      btn.classList.toggle('active', isAct);
      btn.setAttribute('aria-selected', String(isAct));
    }

    if (isAgentTab(tab)) renderAgentWorkspace();
    if (tab === 'journal') void journalController.refresh();
  }

  function getLocalAgentForTab(tab: AgentTabId): LocalAgentCliView | undefined {
    if (tab === 'codex') return localAgents.find(a => a.providerId === 'codex_cli');
    if (tab === 'claude') return localAgents.find(a => a.providerId === 'claude_code_cli');
    return undefined;
  }

  function resolveActiveApiConnection(): AiProviderConnectionView | null {
    if (aiConnections.length === 0) return null;
    if (selectedApiConnId) {
      const found = aiConnections.find(c => c.connectionId === selectedApiConnId);
      if (found) return found;
    }
    return aiConnections.find(c => c.isDefault) ?? aiConnections[0] ?? null;
  }

  function threadsForTab(tab: AgentTabId): AgentThreadView[] {
    return threads.filter(t => t.agentTab === tab);
  }

  function getCurrentThread(): AgentThreadView | null {
    if (!isAgentTab(activeTab)) return null;
    const tid = activeThreadByTab[activeTab];
    if (!tid) return null;
    return threads.find(t => t.threadId === tid) ?? null;
  }

  function upsertLocalThread(updated: AgentThreadView): void {
    const idx = threads.findIndex(t => t.threadId === updated.threadId);
    if (idx >= 0) threads[idx] = updated;
    else threads.unshift(updated);
    threads.sort((a, b) => Date.parse(b.updatedUtc) - Date.parse(a.updatedUtc));
    const tab = updated.agentTab as AgentTabId;
    if (tab === 'codex' || tab === 'claude' || tab === 'api') {
      activeThreadByTab[tab] = updated.threadId;
    }
  }

  async function ensureActiveThread(tab: AgentTabId): Promise<AgentThreadView> {
    const existing = getCurrentThread();
    if (existing && existing.agentTab === tab) return existing;
    const resp = await host.api('/api/ai/threads', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ agentTab: tab }),
    });
    const data = await resp.json() as { thread: AgentThreadView; threads: AgentThreadView[] };
    threads = data.threads ?? [data.thread, ...threads];
    activeThreadByTab[tab] = data.thread.threadId;
    return data.thread;
  }

  function scrollFeedToBottom(): void {
    threadFeed.scrollTop = threadFeed.scrollHeight;
  }

  function downloadPluginZip(p: WorkspacePluginView): void {
    void host.run(async () => {
      const resp = await host.api(`/api/plugins/${encodeURIComponent(p.slug)}/export`);
      const url = URL.createObjectURL(await resp.blob());
      const a = document.createElement('a'); a.href = url; a.download = `${p.slug}.pmplugin.zip`;
      document.body.append(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 60000);
      host.setStatus(`Exported "${p.name}" (${p.slug}.pmplugin.zip) to share.`);
    });
  }

  function jumpToPluginRunner(slug: string): void {
    const found = plugins.find(p => p.slug === slug);
    selectSubTab('plugins');
    if (found) {
      activePluginForRun = found;
      renderPlugins();
      renderRunner();
      runnerCard.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
    }
  }

  function jumpToSourceThread(threadId: string): void {
    const found = threads.find(t => t.threadId === threadId);
    if (!found) {
      host.setStatus('Origin thread is no longer in this workspace.');
      return;
    }
    const tab: AgentTabId = found.agentTab === 'codex' || found.agentTab === 'claude' ? found.agentTab : 'api';
    activeThreadByTab[tab] = found.threadId;
    selectSubTab(tab);
  }

  // =========================================================================
  // RENDERERS
  // =========================================================================

  function renderTabStatus(): void {
    const codexAgent = localAgents.find(a => a.providerId === 'codex_cli');
    const claudeAgent = localAgents.find(a => a.providerId === 'claude_code_cli');
    dotCodex.classList.toggle('ready', Boolean(codexAgent?.canRunInWorkspace));
    dotClaude.classList.toggle('ready', Boolean(claudeAgent?.canRunInWorkspace));
    dotApi.classList.toggle('ready', aiConnections.length > 0);

    pluginsCountPill.textContent = String(plugins.length);
    pluginsCountPill.hidden = plugins.length === 0;
  }

  function renderComposerChrome(): void {
    if (!isAgentTab(activeTab)) return;
    if (activeTab === 'api') {
      modeToggleBtn.textContent = apiAskBeforeEdits ? 'Ask before edits' : 'Auto-apply';
      modeToggleBtn.classList.toggle('on', apiAskBeforeEdits);
      const conn = resolveActiveApiConnection();
      modelPillBtn.hidden = false;
      modelPillBtn.textContent = conn ? `${conn.name} · ${conn.model}` : 'Configure API…';
      promptInput.placeholder = conn
        ? `Message ${conn.name}… (Enter to send)`
        : 'Configure an AI API key above to start a thread…';
      const disabled = !conn;
      promptInput.disabled = disabled;
      sendBtn.disabled = disabled;
    } else {
      const local = getLocalAgentForTab(activeTab);
      const label = activeTab === 'codex' ? 'Codex' : 'Claude Code';
      modeToggleBtn.textContent = cliAllowEdits ? 'Allow edits' : 'Read-only';
      modeToggleBtn.classList.toggle('on', cliAllowEdits);
      modelPillBtn.hidden = !local?.version;
      modelPillBtn.textContent = local?.version ?? '';
      promptInput.placeholder = local?.canRunInWorkspace
        ? `Ask ${label}… (Enter to send, Shift+Enter for newline)`
        : `${label} CLI not installed on host`;
      const disabled = !local?.canRunInWorkspace;
      promptInput.disabled = disabled;
      sendBtn.disabled = disabled;
    }
  }

  function renderApiConfig(): void {
    const prevProv = aiProvider.value;
    aiProvider.replaceChildren();
    const labels: Record<string, string> = {
      openai: 'OpenAI / Codex API',
      anthropic: 'Anthropic Claude API',
      gemini: 'Google Gemini API',
      openai_compatible: 'Ollama / OpenAI-Compatible',
      mock_test: 'Offline Test Harness',
    };
    const apiOnly = supportedAiProviders.filter(p => !p.endsWith('_cli'));
    for (const p of apiOnly) aiProvider.append(new Option(labels[p] ?? p, p));
    if (prevProv && apiOnly.includes(prevProv)) aiProvider.value = prevProv;
    else applyProviderDefaults();

    apiConnList.replaceChildren();
    const activeConn = resolveActiveApiConnection();
    for (const c of aiConnections) {
      const row = el('div', `m09-item${activeConn?.connectionId === c.connectionId ? ' active' : ''}`);
      const info = el('div', 'm09-item-info');
      info.append(
        el('strong', undefined, `${c.name}${activeConn?.connectionId === c.connectionId ? ' · Active' : ''}`),
        el('span', 'muted', `${c.provider} · ${c.model}${c.maskedApiKey ? ` · ${c.maskedApiKey}` : ''}`),
      );
      const acts = el('div', 'm09-item-actions');
      if (activeConn?.connectionId !== c.connectionId) {
        const useBtn = el('button', 'm09-chip-btn primary', 'Use'); useBtn.type = 'button';
        useBtn.onclick = () => {
          selectedApiConnId = c.connectionId;
          apiConfigOpen = false;
          renderApiConfig();
          renderAgentWorkspace();
        };
        acts.append(useBtn);
      }
      const testBtn = el('button', 'm09-chip-btn', 'Test'); testBtn.type = 'button';
      testBtn.onclick = () => void host.run(async () => {
        const resp = await host.api(`/api/ai/connections/${c.connectionId}/test`, { method: 'POST' });
        const data = await resp.json() as { ok: boolean; message: string; latencyMs: number };
        host.setStatus(`${c.name}: ${data.message} (${data.latencyMs} ms)`);
      });
      const delBtn = el('button', 'm09-chip-btn danger', '×'); delBtn.type = 'button';
      delBtn.onclick = () => void host.run(async () => {
        const resp = await host.api(`/api/ai/connections/${c.connectionId}`, { method: 'DELETE' });
        const data = await resp.json() as { connections: AiProviderConnectionView[] };
        aiConnections = data.connections;
        if (selectedApiConnId === c.connectionId) selectedApiConnId = null;
        renderTabStatus();
        renderApiConfig();
        renderAgentWorkspace();
      });
      acts.append(testBtn, delBtn);
      row.append(info, acts);
      apiConnList.append(row);
    }
  }

  function renderAgentWorkspace(): void {
    if (!isAgentTab(activeTab)) return;
    const tab = activeTab;
    const tabThreads = threadsForTab(tab);
    const active = getCurrentThread();

    // Header chrome
    threadPickerTitle.textContent = active ? active.title : (tabThreads.length > 0 ? `New thread (${tabThreads.length} saved)` : 'New thread');
    promoteOpenBtn.disabled = !active || active.messages.length === 0;
    apiConfigBtn.hidden = tab !== 'api';

    // Drawers
    threadDrawer.hidden = !threadDrawerOpen;
    if (threadDrawerOpen) {
      threadDrawerLabel.textContent = `Threads (${tabThreads.length})`;
      threadListEl.replaceChildren();
      if (tabThreads.length === 0) {
        threadListEl.append(el('div', 'muted', 'No saved threads yet. Send a prompt below to start one.'));
      } else {
        for (const t of tabThreads) {
          const item = el('div', `m11-thread-item${active?.threadId === t.threadId ? ' active' : ''}`);
          item.dataset.threadId = t.threadId;
          const mainBtn = el('button', 'm11-thread-item-main'); mainBtn.type = 'button';
          mainBtn.append(el('span', 'm11-thread-item-title', t.title));
          const meta = el('div', 'm11-thread-item-meta');
          meta.append(el('span', undefined, `${t.messages.length} msg · ${formatRelativeAge(t.updatedUtc)}`));
          if (t.generatedPluginSlugs.length > 0) {
            meta.append(el('span', 'm11-pill green', `${t.generatedPluginSlugs.length} plugin`));
          }
          mainBtn.append(meta);
          mainBtn.onclick = () => {
            activeThreadByTab[tab] = t.threadId;
            threadDrawerOpen = false;
            pendingApprovals = [];
            renderAgentWorkspace();
          };
          const delBtn = el('button', 'm11-thread-del', '×'); delBtn.type = 'button'; delBtn.title = 'Delete thread';
          delBtn.onclick = (e) => {
            e.stopPropagation();
            void host.run(async () => {
              const resp = await host.api(`/api/ai/threads/${t.threadId}`, { method: 'DELETE' });
              const data = await resp.json() as { threads: AgentThreadView[] };
              threads = data.threads;
              if (activeThreadByTab[tab] === t.threadId) {
                activeThreadByTab[tab] = threadsForTab(tab)[0]?.threadId ?? null;
              }
              renderAgentWorkspace();
              host.setStatus(`Deleted thread "${t.title}".`);
            });
          };
          item.append(mainBtn, delBtn);
          threadListEl.append(item);
        }
      }
    }

    promoteSheet.hidden = !promoteSheetOpen || !active;
    if (promoteSheetOpen && active) {
      const execTools = active.messages.flatMap(m => m.toolTraces ?? [])
        .filter(tr => tr.status === 'executed' && !tr.toolName.startsWith('plugin_'))
        .map(tr => tr.toolName);
      promoteStepPreview.textContent = execTools.length > 0
        ? `Workflow steps captured: ${execTools.join(' → ')}`
        : 'Default steps: workspace_get_summary → calculix_lint_deck';
    }

    apiConfigDrawer.hidden = tab !== 'api' || !apiConfigOpen;
    if (!apiConfigDrawer.hidden) renderApiConfig();

    // Conversation Feed
    threadFeed.replaceChildren();
    const localAgent = getLocalAgentForTab(tab);
    const hasMessages = Boolean(active && active.messages.length > 0) || Boolean(livePendingUserPrompt);

    if ((tab === 'codex' || tab === 'claude') && !localAgent?.canRunInWorkspace && !hasMessages) {
      const box = el('div', 'm11-setup-box');
      const agentName = tab === 'codex' ? 'OpenAI Codex CLI' : 'Claude Code CLI';
      box.append(
        el('h3', undefined, `${agentName} not detected`),
        el('p', undefined, localAgent?.status === 'disabled_by_policy'
          ? 'Local agent execution is disabled by server policy. Enable MUSTELEM_WEB_ENABLE_LOCAL_AGENT_CLI=1 or use AI API / MCP.'
          : `Install ${agentName} on this host to run directly with your local subscription login, or connect via API key.`),
      );
      if (localAgent?.installHint) {
        box.append(el('pre', 'm11-code', localAgent.installHint));
      }
      const actions = el('div', 'm11-actions-row');
      const useApiBtn = el('button', 'm09-btn primary', 'Use AI API instead →'); useApiBtn.type = 'button';
      useApiBtn.onclick = () => selectSubTab('api');
      const useMcpBtn = el('button', 'm09-btn', 'External MCP setup'); useMcpBtn.type = 'button';
      useMcpBtn.onclick = () => selectSubTab('mcp');
      actions.append(useApiBtn, useMcpBtn);
      box.append(actions);
      threadFeed.append(box);
      renderComposerChrome();
      return;
    }

    if (!hasMessages) {
      const empty = el('div', 'm11-empty-agent');
      const head = el('div', 'm11-empty-head');
      const statusRow = el('div', 'm11-empty-status');
      const dot = el('span', 'm11-tab-dot ready');
      const activeConn = resolveActiveApiConnection();
      const statusText = tab === 'codex'
        ? `OpenAI Codex${localAgent?.version ? ` · ${localAgent.version}` : ''} · MCP ready`
        : tab === 'claude'
          ? `Claude Code${localAgent?.version ? ` · ${localAgent.version}` : ''} · MCP ready`
          : activeConn
            ? `${activeConn.name} · ${activeConn.model}`
            : 'Configure your AI API provider above';
      if (tab === 'api' && !activeConn) dot.classList.remove('ready');
      statusRow.append(dot, document.createTextNode(statusText));

      head.append(
        statusRow,
        el('h3', undefined, tab === 'codex' ? 'Codex workspace thread' : tab === 'claude' ? 'Claude Code thread' : 'AI engineering thread'),
        el('p', undefined, 'Inspect your Mustelem model, lint or debug CalculiX decks, accept changes, then save successful threads as reusable plugins.'),
      );

      const starters = el('div', 'm11-starter-list');
      for (const [label, promptText] of STARTER_GOALS) {
        const btn = el('button', 'm11-starter-btn');
        btn.type = 'button';
        btn.append(el('span', undefined, label), el('span', 'm11-starter-arrow', '→'));
        btn.onclick = () => {
          promptInput.value = promptText;
          promptInput.focus();
        };
        starters.append(btn);
      }
      empty.append(head, starters);
      threadFeed.append(empty);
      renderComposerChrome();
      return;
    }

    // Subtle thread goal bar at top of multi-turn conversations (or when goal differs from turn 1)
    const firstUserMsg = active?.messages.find(m => m.role === 'user')?.content;
    if (active && active.goal && (active.messages.length > 2 || active.goal !== firstUserMsg)) {
      const goalStrip = el('div', 'm11-goal-strip');
      goalStrip.append(el('span', 'm11-goal-label', 'Goal'), el('span', undefined, active.goal));
      threadFeed.append(goalStrip);
    }

    // Saved messages
    const agentDisplay = tab === 'codex' ? 'Codex' : tab === 'claude' ? 'Claude Code' : (resolveActiveApiConnection()?.name ?? 'AI');
    for (const msg of active?.messages ?? []) {
      threadFeed.append(renderMessageBubble(msg.role, msg.content, msg.toolTraces ?? undefined, agentDisplay));
    }

    // Optimistic live user prompt & streaming assistant bubble
    if (livePendingUserPrompt) {
      threadFeed.append(renderMessageBubble('user', livePendingUserPrompt, undefined, agentDisplay));
    }
    if (liveStreamMsg && (liveStreamMsg.content || liveStreamMsg.traces.length > 0)) {
      threadFeed.append(renderMessageBubble('assistant', liveStreamMsg.content, liveStreamMsg.traces, agentDisplay));
    }
    if (liveStreamStatus) {
      const s = el('div', 'm11-stream-status'); s.id = 'm11-stream-status';
      s.append(el('span', 'm11-pulse-dot'), el('span', undefined, liveStreamStatus));
      threadFeed.append(s);
    }

    // Inline Proposed Modifications (Accept / Reject) card
    if (pendingApprovals.length > 0 && (!pendingApprovalThreadId || pendingApprovalThreadId === active?.threadId)) {
      const modCard = el('div', 'm11-mod-card'); modCard.id = 'm11-mod-card';
      const head = el('div', 'm11-mod-head');
      head.append(
        el('span', undefined, `Proposed modification${pendingApprovals.length > 1 ? 's' : ''} (${pendingApprovals.length})`),
        el('span', 'm11-pill warn', 'Review'),
      );
      modCard.append(head);

      for (const call of pendingApprovals) {
        const item = el('div', 'm11-mod-item');
        item.append(el('code', undefined, call.toolName), el('div', 'm11-desc', call.description));
        const argDet = el('details', 'm11-json-details');
        argDet.append(el('summary', undefined, 'Inspect parameters'));
        argDet.append(el('pre', 'm11-code', JSON.stringify(call.arguments ?? {}, null, 2)));
        item.append(argDet);
        modCard.append(item);
      }

      const actions = el('div', 'm11-mod-actions');
      const acceptBtn = el('button', 'primary', 'Accept changes'); acceptBtn.type = 'button'; acceptBtn.id = 'm11-accept-mods';
      const rejectBtn = el('button', undefined, 'Reject'); rejectBtn.type = 'button'; rejectBtn.id = 'm11-reject-mods';
      acceptBtn.onclick = () => void host.run(async () => {
        const toApprove = [...pendingApprovals];
        const tid = pendingApprovalThreadId ?? active?.threadId ?? null;
        const cid = pendingApprovalConnId ?? resolveActiveApiConnection()?.connectionId ?? null;
        const resp = await host.api('/api/ai/chat/approve', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ connectionId: cid, approvedCalls: toApprove, threadId: tid }),
        });
        const data = await resp.json() as AiChatResponseView;
        pendingApprovals = [];
        pendingApprovalThreadId = null;
        if (data.thread) upsertLocalThread(data.thread);
        if (data.pluginsMutated) await refreshPluginsOnly();
        if (data.workspaceMutated) {
          await host.refreshWorkspace();
          await host.displayScene();
        }
        renderTabStatus();
        renderAgentWorkspace();
        scrollFeedToBottom();
        host.setStatus('Accepted and applied agent modifications.');
      });
      rejectBtn.onclick = () => {
        pendingApprovals = [];
        pendingApprovalThreadId = null;
        renderAgentWorkspace();
        host.setStatus('Discarded proposed modifications.');
      };
      actions.append(acceptBtn, rejectBtn);
      modCard.append(actions);
      threadFeed.append(modCard);
    }

    // Inline Resulting Plugins bar (shows plugins born from this thread!)
    if (active && active.generatedPluginSlugs.length > 0) {
      for (const slug of active.generatedPluginSlugs) {
        const plg = plugins.find(p => p.slug === slug);
        const bar = el('div', 'm11-result-plugin-bar');
        bar.dataset.linkedPlugin = slug;
        const info = el('div', 'm11-result-plugin-info');
        info.append(
          el('span', undefined, 'Resulting reusable plugin'),
          el('strong', undefined, plg ? plg.name : slug),
        );
        const acts = el('div', 'm11-result-plugin-actions');
        const runBtn = el('button', 'm09-chip-btn primary', 'Run'); runBtn.type = 'button';
        runBtn.onclick = () => jumpToPluginRunner(slug);
        acts.append(runBtn);
        if (plg) {
          const shareBtn = el('button', 'm09-chip-btn', 'Share'); shareBtn.type = 'button';
          shareBtn.onclick = () => downloadPluginZip(plg);
          acts.append(shareBtn);
        }
        bar.append(info, acts);
        threadFeed.append(bar);
      }
    }

    renderComposerChrome();
  }

  function renderMessageBubble(
    role: 'user' | 'assistant',
    content: string,
    traces: AgentThreadToolTraceView[] | undefined,
    agentDisplay: string,
  ): HTMLElement {
    const bubble = el('div', `m11-msg ${role}`);
    if (role === 'assistant') {
      bubble.append(el('div', 'm11-msg-meta', agentDisplay));
    }
    if (content) {
      const body = el('div', 'm11-msg-body');
      appendFormattedProse(body, content);
      bubble.append(body);
    }
    if (traces && traces.length > 0) {
      const det = el('details', 'm11-tool-disclosure');
      const summaryNames = traces.map(t => t.toolName).slice(0, 3).join(', ');
      const suffix = traces.length > 3 ? ` +${traces.length - 3}` : '';
      det.append(el('summary', undefined, `${traces.length} tool${traces.length > 1 ? 's' : ''} · ${summaryNames}${suffix}`));
      const list = el('div', 'm11-tool-trace-list');
      for (const tr of traces) {
        const row = el('div', 'm11-tool-trace-row');
        row.append(
          el('span', undefined, tr.toolName),
          el('span', tr.status === 'executed' ? 'm11-pill green' : tr.status === 'pending_approval' ? 'm11-pill warn' : 'm11-pill err', tr.status),
        );
        list.append(row);
      }
      det.append(list);
      bubble.append(det);
    }
    return bubble;
  }

  function renderPlugins(): void {
    const activePid = host.getActiveProjectId();
    pluginsList.replaceChildren();
    if (plugins.length === 0) {
      pluginsList.append(
        el('div', 'm11-card', 'No reusable plugins saved yet. Complete a thread in Codex, Claude, or AI API and click "Save plugin" — or install a starter template below.'),
      );
    }
    for (const p of plugins) {
      const isPinned = Boolean(activePid && p.pinnedProjectIds.includes(activePid));
      const row = el('div', 'm11-plugin-row');
      if (activePluginForRun?.slug === p.slug) row.classList.add('active');
      const top = el('div', 'm11-plugin-row-top');
      const titleWrap = el('div', 'm11-plugin-title');
      titleWrap.append(el('strong', undefined, p.name));
      const badges = el('div', 'm11-badge-row');
      badges.append(el('span', p.runtime === 'python_sandbox' ? 'm11-pill violet' : 'm11-pill blue', p.runtime === 'python_sandbox' ? 'Python' : 'Workflow'));
      if (isPinned) badges.append(el('span', 'm11-pill green', 'Pinned'));
      top.append(titleWrap, badges);
      row.append(top);

      if (p.sourceThreadTitle) {
        const originBtn = el('button', 'm11-origin-link', `↳ From thread: ${p.sourceThreadTitle}`);
        originBtn.type = 'button';
        originBtn.onclick = () => { if (p.sourceThreadId) jumpToSourceThread(p.sourceThreadId); };
        row.append(originBtn);
      }

      row.append(el('div', 'm11-desc', p.goalSummary || p.description || p.slug));

      const actions = el('div', 'm11-actions-row');
      const runBtn = el('button', 'm09-chip-btn primary', 'Run'); runBtn.type = 'button'; runBtn.dataset.pluginRun = p.slug;
      runBtn.onclick = () => { activePluginForRun = p; renderPlugins(); renderRunner(); };
      const shareZipBtn = el('button', 'm09-chip-btn', 'Share (.zip)'); shareZipBtn.type = 'button'; shareZipBtn.dataset.pluginShare = p.slug;
      shareZipBtn.onclick = () => downloadPluginZip(p);
      const copyJsonBtn = el('button', 'm09-chip-btn', 'Copy JSON'); copyJsonBtn.type = 'button';
      copyJsonBtn.onclick = () => {
        void navigator.clipboard?.writeText(buildShareablePluginJson(p));
        host.setStatus(`Copied shareable JSON manifest for "${p.name}".`);
      };
      const editBtn = el('button', 'm09-chip-btn', 'Edit'); editBtn.type = 'button';
      editBtn.onclick = () => loadPluginIntoStudio(p);
      const pinBtn = el('button', 'm09-chip-btn', isPinned ? 'Unpin' : 'Pin'); pinBtn.type = 'button';
      pinBtn.onclick = () => void host.run(async () => {
        const resp = await host.api(`/api/plugins/${encodeURIComponent(p.slug)}/pin`, {
          method: 'POST', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ pinned: !isPinned }),
        });
        const data = await resp.json() as { plugins: WorkspacePluginView[] };
        plugins = data.plugins;
        renderPlugins();
      });
      const delBtn = el('button', 'm09-chip-btn danger', '×'); delBtn.type = 'button';
      delBtn.onclick = () => void host.run(async () => {
        const resp = await host.api(`/api/plugins/${encodeURIComponent(p.slug)}`, { method: 'DELETE' });
        const data = await resp.json() as { plugins: WorkspacePluginView[] };
        plugins = data.plugins;
        if (activePluginForRun?.slug === p.slug) activePluginForRun = null;
        renderTabStatus();
        renderPlugins();
        renderRunner();
        host.setStatus(`Deleted plugin "${p.slug}".`);
      });

      actions.append(runBtn, shareZipBtn, copyJsonBtn, pinBtn, editBtn, delBtn);
      row.append(actions);
      pluginsList.append(row);
    }

    // Starter Templates
    templatesList.replaceChildren();
    for (const t of templates) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      const strong = el('strong', undefined, t.name); strong.style.whiteSpace = 'normal';
      info.append(strong, el('span', 'muted', `${t.runtime === 'python_sandbox' ? 'Python SDK' : 'Workflow'} · ${t.description}`));
      const addBtn = el('button', 'm09-chip-btn primary', '+ Install'); addBtn.type = 'button';
      addBtn.dataset.installTemplate = t.templateId;
      addBtn.onclick = () => void host.run(async () => {
        const resp = await host.api('/api/plugins/from-template', {
          method: 'POST', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ templateId: t.templateId, pinToActiveProject: true }),
        });
        const data = await resp.json() as { plugin: WorkspacePluginView; plugins: WorkspacePluginView[] };
        plugins = data.plugins;
        activePluginForRun = data.plugin;
        templatesDetails.open = false;
        renderTabStatus();
        renderPlugins();
        renderRunner();
        host.setStatus(`Installed starter plugin "${data.plugin.name}".`);
      });
      row.append(info, addBtn);
      templatesList.append(row);
    }
  }

  function loadPluginIntoStudio(p: WorkspacePluginView): void {
    studioDetails.open = true;
    stName.value = p.name;
    stSlug.value = p.slug;
    stSlug.dataset.manual = '1';
    stCat.value = p.category;
    stRuntime.value = p.runtime;
    stDesc.value = p.description;
    for (const [k, chk] of Object.entries(permChecks)) chk.checked = p.permissions.includes(k);
    stParams.value = JSON.stringify(p.parameters, null, 2);
    stSteps.value = JSON.stringify(p.workflowSteps, null, 2);
    if (p.pythonScript) stPy.value = p.pythonScript;
    syncRuntimeUi();
    studioDetails.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  }

  function renderRunner(): void {
    if (!activePluginForRun) {
      runnerCard.hidden = true;
      return;
    }
    const p = activePluginForRun;
    runnerCard.hidden = false;
    runnerTitle.textContent = `Run: ${p.name}`;
    runnerMeta.textContent = `${p.runtime === 'python_sandbox' ? 'Sandboxed Python SDK' : `${p.workflowSteps.length}-step workflow`} · perms: ${p.permissions.join(', ')}`;
    runnerFields.replaceChildren();
    if (p.parameters.length === 0) {
      runnerFields.append(el('div', 'muted', 'No parameters required.'));
    } else {
      for (const spec of p.parameters) {
        if (spec.type === 'boolean') {
          const chk = el('input'); chk.type = 'checkbox'; chk.dataset.paramKey = spec.key;
          chk.checked = spec.defaultValue === 'true';
          const lbl = el('label', 'm10-check-inline'); lbl.append(chk, document.createTextNode(spec.label));
          runnerFields.append(lbl);
        } else if (spec.type === 'select' && spec.options?.length) {
          const sel = el('select'); sel.dataset.paramKey = spec.key;
          for (const opt of spec.options) sel.append(new Option(opt, opt));
          if (spec.defaultValue) sel.value = spec.defaultValue;
          runnerFields.append(mkField(spec.label, sel));
        } else if (spec.type === 'multiline') {
          const ta = el('textarea'); ta.rows = 3; ta.dataset.paramKey = spec.key;
          ta.value = spec.defaultValue ?? '';
          runnerFields.append(mkField(spec.label, ta));
        } else {
          const inp = el('input'); inp.dataset.paramKey = spec.key;
          inp.type = 'text';
          if (spec.type === 'number') inp.inputMode = 'decimal';
          inp.value = spec.defaultValue ?? '';
          const lblText = spec.unit ? `${spec.label} (${spec.unit})` : spec.label;
          runnerFields.append(mkField(lblText, inp));
        }
      }
    }
    renderRunResult();
  }

  function renderRunResult(): void {
    runnerOutput.replaceChildren();
    if (!lastRun || (activePluginForRun && lastRun.pluginSlug !== activePluginForRun.slug)) return;
    const head = el('div', 'm11-run-head');
    head.append(
      el('span', lastRun.status === 'succeeded' ? 'm11-pill green' : 'm11-pill err', lastRun.status.toUpperCase()),
      el('span', 'muted', `${lastRun.durationMs} ms · ${lastRun.steps.length} step(s)`),
    );
    runnerOutput.append(head);
    if (lastRun.error) runnerOutput.append(el('div', 'm09-err', lastRun.error));
    if (lastRun.logs.length > 0) runnerOutput.append(el('pre', 'm11-code', lastRun.logs.join('\n')));
    if (Object.keys(lastRun.outputs).length > 0) {
      const det = el('details', 'm11-json-details');
      det.append(el('summary', undefined, 'Structured output'));
      det.append(el('pre', 'm11-code', JSON.stringify(lastRun.outputs, null, 2)));
      runnerOutput.append(det);
    }
  }

  function renderTokens(): void {
    issuedBanner.replaceChildren();
    if (newlyIssuedToken) {
      issuedBanner.hidden = false;
      issuedBanner.append(
        el('strong', undefined, 'Copy your new API token now (shown once):'),
        el('code', 'm11-token-code', newlyIssuedToken),
      );
      const copyBtn = el('button', 'm09-chip-btn primary', 'Copy token'); copyBtn.type = 'button';
      copyBtn.onclick = () => { void navigator.clipboard?.writeText(newlyIssuedToken!); host.setStatus('Copied API token.'); };
      issuedBanner.append(copyBtn);
    } else {
      issuedBanner.hidden = true;
    }

    tokenList.replaceChildren();
    if (tokens.length === 0) {
      tokenList.append(el('div', 'muted', 'Generate a scoped PAT to connect external IDEs (Antigravity, Cursor, VS Code).'));
    }
    for (const t of tokens) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(
        el('strong', undefined, `${t.name} (${t.prefix}…)`),
        el('span', 'muted', `scopes: ${t.scopes.join(', ')}${t.projectId ? ' · project-pinned' : ''}`),
      );
      const revBtn = el('button', 'm09-chip-btn danger', 'Revoke'); revBtn.type = 'button';
      revBtn.onclick = () => void host.run(async () => {
        const resp = await host.api(`/api/integrations/tokens/${t.tokenId}`, { method: 'DELETE' });
        const data = await resp.json() as { tokens: ApiTokenSummaryView[] };
        tokens = data.tokens;
        renderTokens();
        host.setStatus(`Revoked API token "${t.name}".`);
      });
      row.append(info, revBtn);
      tokenList.append(row);
    }
  }

  function renderConnectors(): void {
    mcpBanner.replaceChildren(
      el('strong', undefined, 'External IDEs & Agents (Streamable HTTP MCP)'),
      el('div', 'muted', `${mcpMeta.mcpUrl || '/api/mcp'} · ${mcpMeta.toolCount} specialized Mustelem & CalculiX tools`),
    );
    connectorsList.replaceChildren();
    for (const c of connectors) {
      const card = el('div', 'm11-card');
      card.dataset.connectorId = c.clientId;
      const head = el('div', 'm11-card-head');
      head.append(el('strong', undefined, c.name), el('span', 'm11-pill blue', c.transport));
      const tag = el('div', 'm11-desc', c.tagline);
      const actions = el('div', 'm11-actions-row');
      const dlBtn = el('button', 'm09-chip-btn primary', 'Download (.zip)'); dlBtn.type = 'button';
      dlBtn.dataset.downloadBundle = c.clientId;
      dlBtn.onclick = () => void host.run(async () => {
        const resp = await host.api(c.bundleDownloadPath);
        const url = URL.createObjectURL(await resp.blob());
        const a = document.createElement('a'); a.href = url; a.download = `mustelem-${c.clientId}-plugin.zip`;
        document.body.append(a); a.click(); a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 60000);
        host.setStatus(`Downloaded ${c.name} bundle (.zip).`);
      });
      const copyBtn = el('button', 'm09-chip-btn', 'Copy setup'); copyBtn.type = 'button';
      copyBtn.onclick = () => { void navigator.clipboard?.writeText(c.setupCommandOrSnippet); host.setStatus(`Copied ${c.name} setup.`); };
      actions.append(dlBtn, copyBtn);

      const snipDet = el('details', 'm11-json-details');
      snipDet.append(el('summary', undefined, `View ${c.configFileName}`), el('pre', 'm11-code', c.setupCommandOrSnippet));
      card.append(head, tag, actions, snipDet);
      connectorsList.append(card);
    }
  }

  function renderLintReport(): void {
    lintOut.replaceChildren();
    if (!lastLint) {
      lintOut.append(el('div', 'muted', 'Check materials, composite shells (S8R/S6), boundary constraints, and estimated DOFs.'));
      return;
    }
    const r = lastLint;
    const head = el('div', 'm11-run-head');
    head.append(
      el('span', r.valid ? 'm11-pill green' : 'm11-pill err', r.valid ? 'DECK VALID' : `${r.errors.length} ERROR(S)`),
      el('span', 'muted', `${r.nodeCount} nodes · ${r.elementCount} elems · ~${r.estimatedDofs} DOFs`),
    );
    lintOut.append(head);
    for (const err of r.errors) lintOut.append(el('div', 'm09-err', `[${err.code}${err.line ? `:L${err.line}` : ''}] ${err.message}`));
    for (const w of r.warnings) lintOut.append(el('div', 'm11-warn-line', `[${w.code}${w.line ? `:L${w.line}` : ''}] ${w.message}`));
  }

  function renderCardRefs(): void {
    const q = refSearch.value.trim().toLowerCase();
    refList.replaceChildren();
    const filtered = cardRefs.filter(c =>
      !q || c.keyword.toLowerCase().includes(q) || c.summary.toLowerCase().includes(q) || c.category.toLowerCase().includes(q));
    for (const c of filtered.slice(0, 10)) {
      const det = el('details', 'm11-ref-item');
      det.append(el('summary', undefined, `${c.keyword} · ${c.category}`), el('div', 'muted', c.summary), el('pre', 'm11-code', c.syntax));
      refList.append(det);
    }
  }

  async function refreshPluginsOnly(): Promise<void> {
    const resp = await host.api('/api/plugins');
    const data = await resp.json() as { plugins: WorkspacePluginView[]; templates: PluginTemplateView[] };
    plugins = data.plugins ?? [];
    templates = data.templates ?? [];
    if (activePluginForRun) activePluginForRun = plugins.find(p => p.slug === activePluginForRun!.slug) ?? null;
    renderTabStatus();
    renderPlugins();
    renderRunner();
  }

  async function refresh(): Promise<void> {
    try {
      const [pResp, iResp, aResp, lResp, tResp, cResp] = await Promise.all([
        host.api('/api/plugins'),
        host.api('/api/integrations/providers'),
        host.api('/api/ai/connections'),
        host.api('/api/ai/local-agents'),
        host.api('/api/ai/threads'),
        host.api('/api/calculix/reference'),
      ]);
      const pData = await pResp.json() as { plugins: WorkspacePluginView[]; templates: PluginTemplateView[] };
      const iData = await iResp.json() as { mcpUrl: string; protocolVersion: string; toolCount: number; connectors: AgentConnectorView[]; tokens: ApiTokenSummaryView[] };
      const aData = await aResp.json() as { connections: AiProviderConnectionView[]; supportedProviders: string[] };
      const lData = await lResp.json() as { enabled: boolean; agents: LocalAgentCliView[] };
      const tData = await tResp.json() as { threads: AgentThreadView[] };
      const cData = await cResp.json() as { cards: CalculixCardRefView[] };

      plugins = pData.plugins ?? [];
      templates = pData.templates ?? [];
      connectors = iData.connectors ?? [];
      tokens = iData.tokens ?? [];
      mcpMeta = { mcpUrl: iData.mcpUrl, protocolVersion: iData.protocolVersion, toolCount: iData.toolCount };
      aiConnections = aData.connections ?? [];
      supportedAiProviders = aData.supportedProviders ?? ['openai', 'anthropic', 'gemini', 'openai_compatible'];
      localAgents = lData.agents ?? [];
      threads = tData.threads ?? [];
      cardRefs = cData.cards ?? [];

      // Restore most recent thread per tab if none selected yet
      for (const tab of ['codex', 'claude', 'api'] as const) {
        const currentId = activeThreadByTab[tab];
        if (!currentId || !threads.some(t => t.threadId === currentId)) {
          activeThreadByTab[tab] = threadsForTab(tab)[0]?.threadId ?? null;
        }
      }
      if (activeTab === 'api' && aiConnections.length === 0) apiConfigOpen = true;
      if (activePluginForRun) activePluginForRun = plugins.find(p => p.slug === activePluginForRun!.slug) ?? null;

      renderTabStatus();
      renderApiConfig();
      renderAgentWorkspace();
      renderPlugins();
      renderRunner();
      renderTokens();
      renderConnectors();
      renderLintReport();
      renderCardRefs();
      await journalController.refresh();
    } catch {
      // Initial unauthenticated boot; retries automatically once signed in
    }
  }

  selectSubTab('codex');

  return {
    refresh,
    selectSubTab,
    getPlugins: () => plugins,
    openPluginForRun: (slug: string) => {
      const target = plugins.find(p => p.slug === slug);
      if (target) {
        activePluginForRun = target;
        selectSubTab('plugins');
        renderPlugins();
        renderRunner();
      }
    },
    getDiagnostics: () => ({
      activeSubTab: activeTab,
      threadCount: threads.length,
      activeThreadId: getCurrentThread()?.threadId ?? null,
      pluginCount: plugins.length,
      templateCount: templates.length,
      connectorCount: connectors.length,
      tokenCount: tokens.length,
      aiConnectionCount: aiConnections.length,
      localAgentCount: localAgents.length,
      availableLocalAgents: localAgents.filter(a => a.canRunInWorkspace).map(a => a.providerId),
      lastRunStatus: lastRun?.status ?? null,
      lastLintValid: lastLint?.valid ?? null,
      automation: journalController.getDiagnostics(),
    }),
  };
}
