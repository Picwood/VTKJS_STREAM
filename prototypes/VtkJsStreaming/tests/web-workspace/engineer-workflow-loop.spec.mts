import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';

const { expect, test } = playwrightTest;

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const CUBE_INP = path.resolve(__dirname, '../../../../portable/tests/fixtures/calculix/cube.inp');
const CUBE_FRD = path.resolve(__dirname, '../../../../portable/tests/fixtures/calculix/cube.frd');
const SHOT_DIR = (process.env.MUSTELEM_ENG_SHOT_DIR ?? process.env.PREPOMAX_ENG_SHOT_DIR) ?? '';

async function capture(page: import('@playwright/test').Page, name: string): Promise<void> {
  if (!SHOT_DIR) return;
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  await page.screenshot({ path: path.join(SHOT_DIR, name), fullPage: false });
}

test.describe('Engineer-Centric Workspace UI & Loop', () => {
  test('exercises compact header, model tree filter/warnings, right co-pilot dock, section cut, setup glyphs, results tree, and optimize binding', async ({ page }) => {
    test.setTimeout(120_000);
    const errors: string[] = [];
    page.on('pageerror', e => errors.push(e.message));

    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto('/workspace.html');
    await expect(page.locator('#open-project')).toBeVisible({ timeout: 30_000 });

    // 1. Import solid cube.inp
    await page.locator('#open-project').click();
    await page.locator('#import-file').setInputFiles(CUBE_INP);
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#project-summary')).toContainText('8 nodes', { timeout: 30_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 30_000 });

    // Solid model MUST hide M10 Composites clutter
    await expect(page.locator('#m10-composites-root')).toBeHidden();

    // Header should be unified and compact (single row with unit badge + workflow tabs)
    const headerHeight = await page.locator('.web-header').evaluate(el => el.getBoundingClientRect().height);
    expect(headerHeight).toBeLessThanOrEqual(68);
    await expect(page.locator('#unit-system-badge')).toBeVisible();

    // Test Model Tree search filter
    await page.locator('#tree-filter-input').fill('Materials');
    await expect(page.locator('#model-tree')).toContainText('Materials');
    await page.locator('#tree-filter-input').fill('');

    // Open live Section Cut right in 1. Model & verify setup glyphs toggle
    await expect(page.locator('#section-cut-toggle')).toBeEnabled();
    await page.locator('#section-cut-toggle').click();
    await expect(page.locator('#section-cut-bar')).toBeVisible();
    await expect(page.locator('#setup-glyphs-toggle')).toBeChecked();

    // Open Co-Pilot dock side-by-side: #prepare-panel AND #plugins-panel AND #web-viewport ALL visible simultaneously!
    await page.locator('#plugins-tab').click();
    await expect(page.locator('#prepare-panel')).toBeVisible();
    await expect(page.locator('#plugins-panel')).toBeVisible();
    await expect(page.locator('#web-viewport canvas')).toBeVisible();
    await page.waitForTimeout(300);
    await capture(page, 'phase1_2_model_copilot_dock.png');

    // Close Co-Pilot dock cleanly via #copilot-close & clear section cut
    await page.locator('#copilot-close').click();
    await expect(page.locator('#plugins-panel')).toBeHidden();
    await page.locator('#model-section-reset').click();
    await expect(page.locator('#section-cut-bar')).toBeHidden();

    // 2. Attach FRD results and test Results Explorer Tree focusing cards cleanly
    await page.locator('#results-tab').click();
    await expect(page.locator('#results-panel')).toBeVisible();
    await page.locator('#result-file').setInputFiles(CUBE_FRD);
    await expect(page.locator('#results-tree-root')).toContainText('Fields & Frames', { timeout: 30_000 });
    await page.locator('#results-tree-root button[data-key="results/card/m09-presentation-card"]').click();
    await expect(page.locator('#m09-presentation-card')).toHaveAttribute('open', '');
    await page.waitForTimeout(300);
    await capture(page, 'phase1_results_explorer_tree.png');

    // 3. Switch to 3. Optimize and bind active 1. Model deck cleanly
    await page.locator('#optimize-tab').click();
    await expect(page.locator('#optimize-bind-active-btn')).toBeVisible();
    await page.locator('#optimize-bind-active-btn').click();
    await expect(page.locator('#optimize-panel')).toContainText('8 nodes', { timeout: 30_000 });
    await page.waitForTimeout(300);
    await capture(page, 'phase4_optimize_active_model.png');

    expect(errors).toEqual([]);
  });
});
