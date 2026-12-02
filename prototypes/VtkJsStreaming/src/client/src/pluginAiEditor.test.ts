import { describe, expect, it } from 'vitest';
import {
  buildShareablePluginJson,
  collectPluginParameterValues,
  formatRelativeAge,
  getAiProviderDefaults,
  parsePluginJsonArray,
  parseSseEventBlock,
  slugifyPluginName,
  type PluginParameterSpecView,
  type WorkspacePluginView,
} from './pluginAiEditor';

describe('M11 pluginAiEditor helpers', () => {
  it('slugifies plugin names safely into lowercase workspace slugs', () => {
    expect(slugifyPluginName('Flange Bolt Margin Check!')).toBe('flange-bolt-margin-check');
    expect(slugifyPluginName('  A  ')).toBe('custom-plugin');
  });

  it('returns sensible provider defaults for OpenAI/Codex, Anthropic, Gemini, and Ollama', () => {
    expect(getAiProviderDefaults('openai')).toMatchObject({ keyRequired: true, baseUrl: 'https://api.openai.com/v1' });
    expect(getAiProviderDefaults('anthropic')).toMatchObject({ keyRequired: true, baseUrl: 'https://api.anthropic.com/v1' });
    expect(getAiProviderDefaults('gemini')).toMatchObject({ keyRequired: true });
    expect(getAiProviderDefaults('openai_compatible')).toMatchObject({ keyRequired: false, baseUrl: 'http://localhost:11434/v1' });
  });

  it('coerces and validates typed plugin parameter values', () => {
    const specs: PluginParameterSpecView[] = [
      { key: 'yieldStress', label: 'Yield stress', type: 'number', min: 1, max: 5000, required: true },
      { key: 'runSolve', label: 'Run solve', type: 'boolean' },
      { key: 'note', label: 'Note', type: 'string', required: false },
    ];
    expect(collectPluginParameterValues(specs, { yieldStress: '235.5', runSolve: true, note: 'QA' }))
      .toEqual({ yieldStress: 235.5, runSolve: true, note: 'QA' });
    expect(() => collectPluginParameterValues(specs, { yieldStress: '0', runSolve: false }))
      .toThrow(/must be >= 1/);
    expect(() => collectPluginParameterValues(specs, { yieldStress: '', runSolve: false }))
      .toThrow(/required/);
  });

  it('parses JSON array definitions and rejects invalid syntax or non-arrays', () => {
    expect(parsePluginJsonArray<{ id: string }>('[{"id":"s1"}]', 'Steps')).toEqual([{ id: 's1' }]);
    expect(parsePluginJsonArray('   ', 'Steps')).toEqual([]);
    expect(() => parsePluginJsonArray('{"not":"array"}', 'Steps')).toThrow(/JSON array/);
    expect(() => parsePluginJsonArray('[bad', 'Steps')).toThrow(/Invalid JSON/);
  });

  it('parses SSE event frames from /api/ai/local-agents/stream and supports local CLI defaults', () => {
    expect(getAiProviderDefaults('codex_cli')).toMatchObject({ keyRequired: false, baseUrl: 'local-cli://codex_cli' });
    expect(getAiProviderDefaults('claude_code_cli')).toMatchObject({ keyRequired: false, baseUrl: 'local-cli://claude_code_cli' });
    const ev = parseSseEventBlock('event: tool_call\ndata: {"kind":"tool_call","toolName":"calculix_lint_deck","status":"executed"}');
    expect(ev).toEqual({ kind: 'tool_call', toolName: 'calculix_lint_deck', status: 'executed' });
    expect(parseSseEventBlock('event: ping\n')).toBeNull();
    expect(parseSseEventBlock('data: {bad-json')).toBeNull();
  });

  it('formats thread relative ages and strips private IDs from shareable plugin JSON', () => {
    const now = Date.parse('2026-12-02T12:00:00Z');
    expect(formatRelativeAge('2026-12-02T11:59:45Z', now)).toBe('just now');
    expect(formatRelativeAge('2026-12-02T11:45:00Z', now)).toBe('15m ago');
    expect(formatRelativeAge('2026-12-02T09:00:00Z', now)).toBe('3h ago');
    expect(formatRelativeAge('2026-11-30T12:00:00Z', now)).toBe('2d ago');

    const plugin: WorkspacePluginView = {
      pluginId: 'private-plugin-guid',
      ownerId: 'private-owner-guid',
      slug: 'shell-audit',
      name: 'Shell Audit',
      version: '1.0.0',
      description: 'Checks composite shell deck',
      author: 'Alice',
      category: 'calculix',
      runtime: 'declarative',
      permissions: ['read_model'],
      parameters: [],
      workflowSteps: [{ id: 's1', label: 'Lint', tool: 'calculix_lint_deck' }],
      tags: ['from-thread'],
      enabled: true,
      pinnedProjectIds: ['proj-1'],
      createdUtc: '2026-12-02T10:00:00Z',
      updatedUtc: '2026-12-02T10:00:00Z',
      sourceThreadId: 'thread-1',
      sourceThreadTitle: 'Audit shell laminate',
      goalSummary: 'Audit composite shell DOFs before solving',
    };
    const shared = JSON.parse(buildShareablePluginJson(plugin)) as Record<string, unknown>;
    expect(shared.slug).toBe('shell-audit');
    expect(shared.goalSummary).toBe('Audit composite shell DOFs before solving');
    expect(shared.sourceThreadTitle).toBe('Audit shell laminate');
    expect(shared.ownerId).toBeUndefined();
    expect(shared.pluginId).toBeUndefined();
  });
});
