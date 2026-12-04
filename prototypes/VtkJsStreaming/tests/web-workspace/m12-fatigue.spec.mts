import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

const SHOT_DIR = (process.env.MUSTELEM_M12_SHOT_DIR ?? process.env.PREPOMAX_M12_SHOT_DIR) ?? '';

async function saveShot(page: import('@playwright/test').Page, name: string): Promise<void> {
  if (!SHOT_DIR) return;
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  await page.screenshot({ path: path.join(SHOT_DIR, name), fullPage: false });
}

// 6-element cantilever beam (2 steps: Step 1 transverse bending + Step 2 axial tension)
// Produces a rich spatial stress & fatigue damage contour gradient from fixed root to free tip!
const CANTILEVER_2STEP_INP = `*Heading
M12 Fatigue Cantilever Beam (2-Step Bending & Tension)
*Node
1,  0.0, 0.0, 0.0
2,  0.0, 1.0, 0.0
3,  0.0, 0.0, 1.0
4,  0.0, 1.0, 1.0
5,  2.0, 0.0, 0.0
6,  2.0, 1.0, 0.0
7,  2.0, 0.0, 1.0
8,  2.0, 1.0, 1.0
9,  4.0, 0.0, 0.0
10, 4.0, 1.0, 0.0
11, 4.0, 0.0, 1.0
12, 4.0, 1.0, 1.0
13, 6.0, 0.0, 0.0
14, 6.0, 1.0, 0.0
15, 6.0, 0.0, 1.0
16, 6.0, 1.0, 1.0
17, 8.0, 0.0, 0.0
18, 8.0, 1.0, 0.0
19, 8.0, 0.0, 1.0
20, 8.0, 1.0, 1.0
21, 10.0, 0.0, 0.0
22, 10.0, 1.0, 0.0
23, 10.0, 0.0, 1.0
24, 10.0, 1.0, 1.0
25, 12.0, 0.0, 0.0
26, 12.0, 1.0, 0.0
27, 12.0, 0.0, 1.0
28, 12.0, 1.0, 1.0
*Element, Type=C3D8, Elset=BEAM_SOLID
1,  1,  5,  6,  2,  3,  7,  8,  4
2,  5,  9, 10,  6,  7, 11, 12,  8
3,  9, 13, 14, 10, 11, 15, 16, 12
4, 13, 17, 18, 14, 15, 19, 20, 16
5, 17, 21, 22, 18, 19, 23, 24, 20
6, 21, 25, 26, 22, 23, 27, 28, 24
*Nset, Nset=ROOT
1, 2, 3, 4
*Nset, Nset=TIP
25, 26, 27, 28
*Material, Name=STEEL_S355
*Elastic
210000.0, 0.3
*Solid section, Elset=BEAM_SOLID, Material=STEEL_S355
*Step
*Static
*Boundary
ROOT, 1, 3, 0.0
*Cload
TIP, 2, 12.0
*Node file
U
*El file
S
*End step
*Step
*Static
*Cload, Op=New
TIP, 1, 25.0
*Node file
U
*El file
S
*End step
`;

test.describe('M12 Fatigue Analysis WebGL2 workflow', () => {
  test('2-step CalculiX solve, Fatigue Loads/FFT preview, Model/ULC, S-N copy-on-edit/cancel, CUDA->CPU fallback run, and 3D WebGL2 FATIGUE/DAMAGE contours', async ({ page }) => {
    test.setTimeout(180_000);
    await page.setViewportSize({ width: 1440, height: 960 });

    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'mustelem-m12-pw-'));
    const inpPath = path.join(tmpDir, 'cantilever_2step.inp');
    fs.writeFileSync(inpPath, CANTILEVER_2STEP_INP, 'utf8');

    try {
      await page.goto('/workspace.html');
      await expect(page.locator('#open-project')).toBeVisible();

      // 1. Import 2-step cantilever beam
      await page.locator('#open-project').click();
      await page.locator('#import-file').setInputFiles(inpPath);
      await page.locator('#import-form button[type="submit"]').click();
      await expect(page.locator('#project-summary')).toContainText('28 nodes', { timeout: 30_000 });
      await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 30_000 });

      // 2. Run hosted CalculiX analysis and open STRESS results
      await expect(page.locator('#run-analysis-btn')).toBeEnabled({ timeout: 15_000 });
      await page.locator('#run-analysis-btn').click();
      await expect(page.locator('#editor-drawer')).toBeVisible();
      await page.locator('#edit-form input[name="jobName"]').fill('Cantilever_2Step_Stress');
      await page.locator('#start-hosted-solve').click();
      await expect(page.locator('.solver-job-item', { hasText: 'Cantilever_2Step_Stress' }).locator('.job-pill')).toContainText('Succeeded', { timeout: 60_000 });
      await expect(page.locator('#open-job-results')).toBeVisible({ timeout: 15_000 });
      await page.locator('#open-job-results').click();
      await expect(page.locator('#results-panel')).toBeVisible({ timeout: 25_000 });
      await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 20_000 });

      // 3. Switch to 02 Results -> Fatigue workbench
      await page.locator('#results-mode-fatigue').click();
      await expect(page.locator('#m12-fatigue-root')).toBeVisible({ timeout: 10_000 });
      await expect(page.locator('#m12-tab-loads')).toBeVisible();

      // 4. Loads tab: configure amplitude/repetitions + Race track 5% reduction + Preview SVG Time History & FFT
      await page.locator('#m12-load-reduction').selectOption('Race track filter 5%');
      await page.locator('#m12-gen-amp-0').fill('1.2');
      await page.locator('#m12-gen-amp-0').dispatchEvent('change');
      await page.locator('#m12-gen-reps-0').fill('50000');
      await page.locator('#m12-gen-reps-0').dispatchEvent('change');
      await expect(page.locator('#m12-dirty-bar')).toBeVisible();

      await page.locator('#m12-preview-btn').click();
      await expect(page.locator('#m12-pane-loads svg.m12-svg')).toHaveCount(2, { timeout: 15_000 });
      await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
      await page.waitForTimeout(250);
      await saveShot(page, 'm12-01-fatigue-loads-and-fft-preview.png');

      // 5. Save edits, verify Model tab shows preserved STRESS source & 2 steps
      await page.locator('#m12-save-setup').click();
      await expect(page.locator('#m12-dirty-bar')).toBeHidden({ timeout: 15_000 });
      await page.locator('#m12-tab-model').click();
      await expect(page.locator('#m12-pane-model')).toContainText('Steps: [1, 2]');
      await expect(page.locator('#m12-pane-model')).toContainText('Per-Part S-N Curve Overrides');

      // 6. S-N Curve tab: verify copy-on-edit Cancel discards changes, then apply preset + Ps=50% shift & save
      await page.locator('#m12-tab-sn').click();
      const origDs1 = await page.locator('#m12-sn-ds1').inputValue();
      await page.locator('#m12-sn-ds1').fill('999');
      await page.locator('#m12-sn-ds1').dispatchEvent('change');
      await expect(page.locator('#m12-dirty-bar')).toBeVisible();
      await page.locator('#m12-cancel-setup').click();
      await expect(page.locator('#m12-dirty-bar')).toBeHidden();
      expect(await page.locator('#m12-sn-ds1').inputValue()).toBe(origDs1);

      await page.locator('#m12-sn-preset').selectOption('Steel S355 (FKM)');
      await page.locator('#m12-sn-apply-preset').click();
      await page.locator('#m12-sn-ps').fill('50');
      await page.locator('#m12-sn-ps').dispatchEvent('change');
      await expect(page.locator('#m12-sn-effective')).toContainText('Ps=50%');
      await page.locator('#m12-save-setup').click();
      await expect(page.locator('#m12-dirty-bar')).toBeHidden({ timeout: 15_000 });
      await page.waitForTimeout(200);
      await saveShot(page, 'm12-02-fatigue-sn-curve-and-model.png');

      // 7. Run & Export tab: launch fatigue with Python CUDA -> verify live execution + honest CUDA fallback notice
      await page.locator('#m12-tab-run').click();
      await expect(page.locator('#m12-pane-run')).toContainText('Python CPU (NumPy)');
      await expect(page.locator('#m12-pane-run')).toContainText('Python CUDA (CuPy)');
      await page.locator('#m12-backend-select').selectOption('Python CUDA');
      await page.locator('#m12-job-name').fill('Cantilever_S355_Fatigue');
      await page.locator('#m12-run-btn').click();

      await expect(page.locator('#m12-jobs-card')).toContainText('Succeeded', { timeout: 60_000 });
      await expect(page.locator('#m12-jobs-card')).toContainText('Max Damage');
      await expect(page.locator('#m12-jobs-card')).toContainText('CUDA unavailable');
      await page.waitForTimeout(250);
      await saveShot(page, 'm12-03-fatigue-run-and-cuda-fallback.png');

      // Verify diagnostics before opening 3D contours
      const diag = await page.evaluate(() => (window as unknown as {
        __workspaceDiagnostics: () => {
          fatigue?: {
            hasStressResults: boolean;
            snPresetCount: number;
            jobCount: number;
            lastJobStatus: string | null;
            lastJobMaxDamage: number | null;
            lastJobCudaFallback: boolean;
          };
        };
      }).__workspaceDiagnostics());
      expect(diag.fatigue?.hasStressResults).toBe(true);
      expect(diag.fatigue?.snPresetCount).toBeGreaterThanOrEqual(6);
      expect(diag.fatigue?.lastJobStatus).toBe('Succeeded');
      expect((diag.fatigue?.lastJobMaxDamage ?? 0)).toBeGreaterThan(0);
      expect(diag.fatigue?.lastJobCudaFallback).toBe(true);

      // 8. Click "Open 3D contours" -> verifies automatic FATIGUE/DAMAGE 3D WebGL2 rendering!
      await page.locator('[data-open-fatigue-job]').first().click();
      await expect(page.locator('#field-summary')).toContainText('Range', { timeout: 25_000 });
      await expect(page.locator('#results-mode-fields')).toHaveClass(/active/);
      const selectedFieldText = await page.locator('#result-field option:checked').textContent();
      expect(selectedFieldText?.toUpperCase()).toContain('FATIGUE');
      expect(selectedFieldText?.toUpperCase()).toContain('DAMAGE');
      await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 20_000 });

      // Fit isometric view so the 3D rainbow fatigue damage gradient fills the viewport cleanly
      await page.locator('#camera').selectOption('isometric');
      await page.locator('#fit').click();
      await page.waitForTimeout(400);
      await saveShot(page, 'm12-04-fatigue-3d-damage-contours.png');

      // 9. Switch back to Fatigue -> Model tab to confirm preserved STRESS source even while viewing FATIGUE!
      await page.locator('#results-mode-fatigue').click();
      await page.locator('#m12-tab-model').click();
      await expect(page.locator('#m12-pane-model')).toContainText('Steps: [1, 2]');
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});
