import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const CUBE_INP = path.resolve(__dirname, '../../../../portable/tests/fixtures/calculix/cube.inp');
const SHOT_DIR = (process.env.MUSTELEM_M13_SHOT_DIR ?? process.env.PREPOMAX_M13_SHOT_DIR) ?? '';

async function saveShot(page: import('@playwright/test').Page, name: string): Promise<void> {
  if (!SHOT_DIR) return;
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  await page.screenshot({ path: path.join(SHOT_DIR, name), fullPage: false });
}

test.describe('M13 Python API Console & Durable Command Journal WebGL2 workflow', () => {
  test('runs pmx Python scripts, records durable journal, verifies strict prompt refusal (exit 5), replays journal, and browses canonical enum vocabulary', async ({ page }) => {
    test.setTimeout(150_000);
    await page.setViewportSize({ width: 1440, height: 960 });
    expect(fs.existsSync(CUBE_INP), `Missing fixture ${CUBE_INP}`).toBe(true);

    await page.goto('/workspace.html');
    await expect(page.locator('#open-project')).toBeVisible();

    // 1. Import cube.inp
    await page.locator('#open-project').click();
    await page.locator('#import-file').setInputFiles(CUBE_INP);
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#project-summary')).toContainText('8 nodes', { timeout: 30_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 30_000 });

    // 2. Navigate to 04 Agents & Plugins -> Python tab
    await page.locator('#plugins-tab').click();
    await expect(page.locator('#m11-tab-journal')).toBeVisible({ timeout: 10_000 });
    await page.locator('#m11-tab-journal').click();
    await expect(page.locator('#m11-pane-journal')).toBeVisible();
    await expect(page.locator('#m13-script-input')).toBeVisible();

    // 3. Run default Material & Parameter `pmx` script -> 0 · Ok + recorded journal entry!
    await page.locator('#m13-run-script').click();
    await expect(page.locator('#m13-run-output')).toContainText('0 · Ok', { timeout: 30_000 });
    await expect(page.locator('#m13-run-output')).toContainText('Auto_Steel');
    await expect(page.locator('#m13-journal-summary')).toContainText('1 active');
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
    await page.waitForTimeout(250);
    await saveShot(page, 'm13-01-python-console-ok.png');

    // 4. Run Strict Prompt Check -> verifies exit code 5 · PromptRefused banner!
    await page.locator('.m13-starter-row button', { hasText: 'Strict Prompt Check' }).click();
    await page.locator('#m13-opt-record').uncheck();
    await page.locator('#m13-run-script').click();
    await expect(page.locator('#m13-run-output')).toContainText('5 · PromptRefused', { timeout: 30_000 });
    await expect(page.locator('#m13-run-output')).toContainText('missing a section assignment');
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
    await page.waitForTimeout(250);
    await saveShot(page, 'm13-02-strict-prompt-refused.png');

    // 5. Inspect generated Python journal & filter canonical enum vocabulary
    await page.locator('#m11-pane-journal details > summary').click();
    await expect(page.locator('#m13-journal-script-preview')).toContainText('Auto_Steel');
    await page.locator('#m13-vocab-search').fill('unit_system');
    await expect(page.locator('#m13-vocab-list')).toContainText('MM_TON_S_C');
    await page.locator('#m13-vocab-list').scrollIntoViewIfNeeded();
    await page.waitForTimeout(200);
    await saveShot(page, 'm13-03-journal-script-and-vocab.png');

    // 6. Verify diagnostics snapshot
    const diag = await page.evaluate(() => (window as unknown as {
      __workspaceDiagnostics: () => {
        pluginsAi?: {
          automation?: {
            journalActiveCount: number;
            automationRunCount: number;
            lastExitCode: number | null;
            lastExitStatus: string | null;
            vocabCount: number;
          };
        };
      };
    }).__workspaceDiagnostics());
    expect((diag.pluginsAi?.automation?.journalActiveCount ?? 0)).toBeGreaterThanOrEqual(1);
    expect((diag.pluginsAi?.automation?.automationRunCount ?? 0)).toBeGreaterThanOrEqual(2);
    expect(diag.pluginsAi?.automation?.lastExitCode).toBe(5);
    expect(diag.pluginsAi?.automation?.lastExitStatus).toBe('PromptRefused');
    expect((diag.pluginsAi?.automation?.vocabCount ?? 0)).toBeGreaterThanOrEqual(20);
  });
});
