import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const FIXTURE_PATH = path.resolve(__dirname, '../../../../scripts/fixtures/composite_shells.inp');
const SHOT_DIR = (process.env.MUSTELEM_M11_SHOT_DIR ?? process.env.PREPOMAX_M11_SHOT_DIR) ?? '';

async function saveShot(page: import('@playwright/test').Page, name: string): Promise<void> {
  if (!SHOT_DIR) return;
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  await page.screenshot({ path: path.join(SHOT_DIR, name), fullPage: false });
}

test.describe('M11 VS Code-style Agent Tabs, Durable Threads, & Reusable Plugin Library WebGL2 workflow', () => {
  test('runs Codex & AI API threads with accept-modifications gate, promotes a thread into a reusable/shareable plugin, executes Python SDK plugins, and verifies MCP connectors + CalculiX lint', async ({ page }) => {
    test.setTimeout(150_000);
    await page.setViewportSize({ width: 1440, height: 960 });
    expect(fs.existsSync(FIXTURE_PATH), `Missing fixture ${FIXTURE_PATH}`).toBe(true);

    await page.goto('/workspace.html');
    await expect(page.locator('#open-project')).toBeVisible();

    // 1. Import composite_shells.inp so the 3D shell mesh renders live beside 04 Agents & Plugins
    await page.locator('#open-project').click();
    await page.locator('#import-file').setInputFiles(FIXTURE_PATH);
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#project-summary')).toContainText('138 nodes', { timeout: 30_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 30_000 });

    // 2. Open 04 Agents & Plugins -> lands cleanly on VS Code-style Codex Agent Tab
    await page.locator('#plugins-tab').click();
    await expect(page.locator('#plugins-panel')).toBeVisible();
    await expect(page.locator('#m11-tab-codex')).toHaveClass(/active/);
    await expect(page.locator('#m11-tab-claude')).toBeVisible();
    await expect(page.locator('#m11-tab-api')).toBeVisible();
    await expect(page.locator('#m11-tab-plugins')).toBeVisible();
    await expect(page.locator('#m11-tab-mcp')).toBeVisible();

    // If local Codex CLI is available (e.g. test fake-codex or host codex), wait for discovery then send a real prompt & promote the thread!
    if ((process.env.MUSTELEM_WEB_CODEX_CLI ?? process.env.PREPOMAX_WEB_CODEX_CLI)) {
      await expect(page.locator('#m11-prompt-input')).toBeEnabled({ timeout: 15_000 });
    } else {
      await page.waitForTimeout(400);
    }
    const promptEnabled = !(await page.locator('#m11-prompt-input').isDisabled());
    if (promptEnabled) {
      await page.locator('#m11-prompt-input').fill('Audit the active composite shell deck and check DOF count.');
      await page.locator('#m11-send-btn').click();
      await expect(page.locator('#m11-thread-feed')).toContainText('Codex', { timeout: 20_000 });
      await expect(page.locator('#m11-thread-feed')).toContainText('828', { timeout: 20_000 });
      await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 20_000 });

      // Promote this Codex thread directly into a named reusable workspace plugin!
      await page.locator('#m11-promote-open').click();
      await expect(page.locator('#m11-promote-sheet')).toBeVisible();
      await page.locator('#m11-promote-name').fill('Shell Laminate Pre-Flight QA');
      await page.locator('#m11-promote-submit').click();
      await expect(page.locator('#m11-promote-sheet')).toBeHidden({ timeout: 15_000 });
      await expect(page.locator('#m11-thread-feed')).toContainText('Shell Laminate Pre-Flight QA', { timeout: 15_000 });
      await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
      await page.waitForTimeout(200);
      await saveShot(page, 'm11-01-codex-agent-thread.png');
    }

    // 3. Switch to AI API tab -> configure offline test harness (auto-collapses cleanly!) -> propose & accept modifications
    await page.locator('#m11-tab-api').click();
    await expect(page.locator('#m11-api-config-drawer')).toBeVisible();
    await page.locator('#m11-ai-provider').selectOption('mock_test');
    await page.locator('#m11-ai-name').fill('Engineering AI');
    await page.locator('#m11-ai-conn-submit').click();
    await expect(page.locator('#m11-api-config-drawer')).toBeHidden({ timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });

    await page.locator('#m11-prompt-input').fill('Create and save a reusable CalculiX audit plugin for my workspace.');
    await page.locator('#m11-send-btn').click();
    await expect(page.locator('#m11-mod-card')).toBeVisible({ timeout: 15_000 });
    await expect(page.locator('#m11-mod-card')).toContainText('plugin_save');
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
    await page.waitForTimeout(200);
    await saveShot(page, 'm11-02-ai-api-accept-modifications.png');

    // Accept modifications -> executes plugin_save and links the resulting plugin right inside the thread!
    await page.locator('#m11-accept-mods').click();
    await expect(page.locator('#m11-mod-card')).toBeHidden({ timeout: 15_000 });
    await expect(page.locator('#m11-thread-feed')).toContainText('AI Generated CalculiX Audit', { timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });

    // Verify thread switcher drawer lists the durable saved thread cleanly
    await page.locator('#m11-thread-picker').click();
    await expect(page.locator('#m11-thread-drawer')).toBeVisible();
    await expect(page.locator('#m11-thread-list')).toContainText('Create and save a reusable CalculiX');
    await page.locator('#m11-thread-picker').click();

    // 4. Switch to Plugins tab (comes second!) -> verify thread-derived plugins show origin thread, Reuse & Share controls
    await page.locator('#m11-tab-plugins').click();
    await expect(page.locator('#m11-pane-plugins')).toBeVisible();
    await expect(page.locator('#m11-plugins-list')).toContainText('AI Generated CalculiX Audit', { timeout: 15_000 });
    await expect(page.locator('#m11-plugins-list')).toContainText('From thread:');

    // Also install & run the starter Python SDK plugin to verify live sandboxed runner
    await page.locator('#m11-templates-card > summary').click();
    await page.locator('button[data-install-template="python-deck-inspector"]').click();
    await expect(page.locator('#m11-runner-card')).toBeVisible({ timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
    await page.locator('#m11-runner-submit').click();
    await expect(page.locator('#m11-runner-output')).toContainText('SUCCEEDED', { timeout: 20_000 });
    await expect(page.locator('#m11-runner-output')).toContainText('est_dofs=828', { timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
    await page.waitForTimeout(200);
    await saveShot(page, 'm11-03-plugins-reuse-and-share.png');

    // Click origin thread link on a thread-derived plugin -> jumps cleanly back to its thread!
    await page.locator('.m11-origin-link').first().click();
    await expect(page.locator('#m11-agent-view')).toBeVisible();

    // 5. Open MCP tab -> lint active CalculiX deck, generate scoped PAT, and verify Antigravity / Claude / Codex / Cursor bundles
    await page.locator('#m11-tab-mcp').click();
    await expect(page.locator('#m11-pane-mcp')).toBeVisible();
    await page.locator('#m11-ccx-lint-active').click();
    await expect(page.locator('#m11-ccx-lint-output')).toContainText('DECK VALID', { timeout: 15_000 });
    await expect(page.locator('#m11-ccx-lint-output')).toContainText('828 DOFs');
    await page.locator('#m11-tokens-card > summary').click();
    await page.locator('#m11-tok-name').fill('Antigravity Local');
    await page.locator('#m11-tok-submit').click();
    await expect(page.locator('#m11-token-issued')).toBeVisible({ timeout: 15_000 });
    await expect(page.locator('#m11-token-issued')).toContainText('mst_');
    await expect(page.locator('#m11-connectors-list')).toContainText('Antigravity Plugin');
    await expect(page.locator('#m11-connectors-list')).toContainText('Claude Code');
    await expect(page.locator('#m11-connectors-list')).toContainText('OpenAI Codex CLI');
    await expect(page.locator('#m11-connectors-list')).toContainText('VS Code / Cursor');
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
    await page.waitForTimeout(200);
    await saveShot(page, 'm11-04-mcp-ide-connectors-and-lint.png');

    // Confirm full M11 diagnostics
    const diag = await page.evaluate(() => (window as unknown as { __workspaceDiagnostics: () => { pluginsAi?: { threadCount: number; pluginCount: number; connectorCount: number; tokenCount: number; aiConnectionCount: number; lastLintValid: boolean } } }).__workspaceDiagnostics());
    expect(diag.pluginsAi?.threadCount).toBeGreaterThanOrEqual(1);
    expect(diag.pluginsAi?.pluginCount).toBeGreaterThanOrEqual(2);
    expect(diag.pluginsAi?.connectorCount).toBe(5);
    expect(diag.pluginsAi?.tokenCount).toBeGreaterThanOrEqual(1);
    expect(diag.pluginsAi?.aiConnectionCount).toBeGreaterThanOrEqual(1);
    expect(diag.pluginsAi?.lastLintValid).toBe(true);
  });
});
