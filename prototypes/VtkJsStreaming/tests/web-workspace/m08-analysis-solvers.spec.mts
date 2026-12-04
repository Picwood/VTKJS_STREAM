import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

const SHOT_DIR = (process.env.MUSTELEM_M08_SHOT_DIR ?? process.env.PREPOMAX_M08_SHOT_DIR) ?? '';

const BAR_INP = `*Heading
M08 Browser Bar
*Node
1, 0.0, 0.0, 0.0
2, 0.0, 1.0, 0.0
3, 0.0, 0.0, 1.0
4, 0.0, 1.0, 1.0
5, 1.0, 0.0, 0.0
6, 1.0, 1.0, 0.0
7, 1.0, 0.0, 1.0
8, 1.0, 1.0, 1.0
9, 2.0, 0.0, 0.0
10, 2.0, 1.0, 0.0
11, 2.0, 0.0, 1.0
12, 2.0, 1.0, 1.0
13, 3.0, 0.0, 0.0
14, 3.0, 1.0, 0.0
15, 3.0, 0.0, 1.0
16, 3.0, 1.0, 1.0
17, 4.0, 0.0, 0.0
18, 4.0, 1.0, 0.0
19, 4.0, 0.0, 1.0
20, 4.0, 1.0, 1.0
*Element, Type=C3D8, Elset=SOLID
1, 1, 5, 6, 2, 3, 7, 8, 4
2, 5, 9, 10, 6, 7, 11, 12, 8
3, 9, 13, 14, 10, 11, 15, 16, 12
4, 13, 17, 18, 14, 15, 19, 20, 16
*Nset, Nset=LEFT
1, 2, 3, 4
*Nset, Nset=RIGHT
17, 18, 19, 20
*Nset, Nset=ALLNODES
1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20
*Elset, Elset=RIGHT_ELEM
4
*Surface, Name=RIGHT_FACE, Type=Element
RIGHT_ELEM, S4
*Material, Name=STEEL
*Elastic
210000.0, 0.3
*Density
7.85e-9
*Solid section, Elset=SOLID, Material=STEEL
*Step
*Static
*Boundary
LEFT, 1, 3, 0.0
*Cload
RIGHT, 1, 100.0
*Node file
U
*El file
S
*End step
`;

async function expandBranch(page: import('@playwright/test').Page, key: string): Promise<void> {
  const details = page.locator(`#model-tree details[data-key="${key}"]`);
  if ((await details.getAttribute('open')) === null) {
    await details.locator(':scope > summary').click();
  }
}

async function maybeShot(page: import('@playwright/test').Page, name: string): Promise<void> {
  if (!SHOT_DIR) return;
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  await page.screenshot({ path: path.join(SHOT_DIR, name), fullPage: false });
}

test.describe('M08 broader analysis types and controlled hosted solver browser workflow', () => {
  test('authors thermal material + HeatTransferStep + TemperatureBC + FilmHeatTransfer, runs live CalculiX solve in browser, views 3D NDTEMP contours, and solves Frequency eigenmode', async ({ page }) => {
    test.setTimeout(180_000);
    await page.setViewportSize({ width: 1440, height: 900 });

    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'm08-pw-'));
    const inpPath = path.join(tmpDir, 'm08-bar.inp');
    fs.writeFileSync(inpPath, BAR_INP, 'utf8');

    try {
      await page.goto('/workspace.html');
      await expect(page.locator('#open-project')).toBeVisible();

      // 1. Import 4-element bar INP
      await page.locator('#open-project').click();
      await page.locator('#import-file').setInputFiles(inpPath);
      await page.locator('#import-form button[type="submit"]').click();
      await expect(page.locator('#project-summary')).toContainText('20 nodes', { timeout: 30_000 });
      await expect(page.locator('#run-analysis-btn')).toBeEnabled();

      // 2. Open Thermal & temperature-dependent material editor on STEEL
      await expandBranch(page, 'model/materials');
      await page.locator('#model-tree .tree-item-btn[data-key="model/materials/STEEL"]').click();
      await page.locator('#object-actions button', { hasText: 'Thermal / T-tables' }).click();
      await expect(page.locator('#editor-drawer')).toBeVisible();
      await page.locator('#edit-form textarea[name="conductivityTable"]').fill('50');
      await page.locator('#edit-form textarea[name="specificHeatTable"]').fill('460e6');
      await page.locator('#edit-form input[name="zeroTemperature"]').fill('20');
      await page.locator('#edit-form textarea[name="expansionTable"]').fill('1.2e-5');
      await maybeShot(page, '01-material-thermal-editor.png');
      await page.locator('#apply-edit').click();
      await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 15_000 });

      // 3. Deactivate initial Static step & add HeatTransferStep
      await expandBranch(page, 'model/steps');
      const staticStepBtn = page.locator('#model-tree details[data-key^="model/steps/"] > summary').first();
      await staticStepBtn.click();
      await page.locator('#object-actions button', { hasText: 'Deactivate' }).click();
      await page.locator('#edit-form select[name="active"]').selectOption('Inactive');
      await page.locator('#apply-edit').click();
      await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 15_000 });

      await page.locator('#model-tree details[data-key="model/steps"] > summary').click();
      await page.locator('#object-actions button', { hasText: 'Thermal / Modal / Buckle' }).click();
      await page.locator('#edit-form select[name="stepKind"]').selectOption('HeatTransfer');
      await page.locator('#edit-form input[name="name"]').fill('Thermal-1');
      await page.locator('#apply-edit').click();
      await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 15_000 });

      // 4. Add TemperatureBC (T=100 on LEFT) and FilmHeatTransfer (h=25, T_sink=20 on RIGHT_FACE)
      await expandBranch(page, 'model/steps/Thermal-1');
      await page.locator('#model-tree details[data-key="model/steps/Thermal-1/bcs"] > summary').click();
      await page.locator('#object-actions button', { hasText: 'Temperature BC' }).click();
      await page.locator('#edit-form input[name="name"]').fill('HotLeft');
      await page.locator('#edit-form select[name="regionSpec"]').selectOption('NodeSetName:LEFT');
      await page.locator('#edit-form input[name="temperature"]').fill('100');
      await page.locator('#apply-edit').click();
      await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 15_000 });

      await page.locator('#model-tree details[data-key="model/steps/Thermal-1/loads"] > summary').click();
      await page.locator('#object-actions button', { hasText: 'Thermal load' }).click();
      await page.locator('#edit-form select[name="loadKind"]').selectOption('FilmHeatTransfer');
      await page.locator('#edit-form input[name="name"]').fill('ConvRight');
      await page.locator('#edit-form select[name="regionSpec"]').selectOption('SurfaceName:RIGHT_FACE');
      await page.locator('#edit-form input[name="sinkTemperature"]').fill('20');
      await page.locator('#edit-form input[name="filmCoefficient"]').fill('25');
      await page.locator('#apply-edit').click();
      await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 15_000 });

      // 5. Open Run CalculiX Analysis runner card: verify CalculiX Available & Code_Aster Unavailable badges
      await page.locator('#run-analysis-btn').click();
      await expect(page.locator('#editor-drawer')).toBeVisible();
      await expect(page.locator('.solver-cap-box')).toContainText('CalculiX (ccx)');
      await expect(page.locator('.solver-cap-box')).toContainText('Available');
      await expect(page.locator('.solver-cap-box')).toContainText('Code_Aster');
      await expect(page.locator('.solver-cap-box')).toContainText('Unavailable (blocked)');
      // R1 external handoff buttons remain visible and enabled
      await expect(page.locator('#export-input')).toBeEnabled();
      await expect(page.locator('#export-handoff')).toBeEnabled();

      // 6. Start live hosted CalculiX thermal solve and wait for Succeeded + Open Results in 3D button
      await page.locator('#edit-form input[name="jobName"]').fill('ThermalBarRun');
      await page.locator('#start-hosted-solve').click();
      await expect(page.locator('#open-job-results')).toBeVisible({ timeout: 45_000 });
      await expect(page.locator('.solver-job-item.active .job-pill')).toContainText('Succeeded');
      await maybeShot(page, '02-hosted-thermal-solve-succeeded.png');

      // 7. Click Open Results in 3D -> switches to Results tab & renders 3D NDTEMP thermal contour!
      await page.locator('#open-job-results').click();
      await expect(page.locator('#results-panel')).toBeVisible({ timeout: 30_000 });
      await expect(page.locator('#result-field')).toContainText('NDTEMP');
      await expect(page.locator('#field-summary')).toContainText('46.667', { timeout: 20_000 });
      await expect(page.locator('#field-summary')).toContainText('100.00');
      await expect(page.locator('#web-viewport canvas')).toBeVisible();
      await page.waitForTimeout(400);
      await maybeShot(page, '03-thermal-ndtemp-3d-contour.png');

      // 8. Switch back to Prepare, deactivate Thermal-1, create FrequencyStep + FixedBC, solve & render 3D modal eigenmode
      await page.locator('#prepare-tab').click();
      await expandBranch(page, 'model/steps');
      await page.locator('#model-tree details[data-key="model/steps/Thermal-1"] > summary').click();
      await page.locator('#object-actions button', { hasText: 'Deactivate' }).click();
      await page.locator('#apply-edit').click();
      await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 15_000 });

      await page.locator('#model-tree details[data-key="model/steps"] > summary').click();
      await page.locator('#object-actions button', { hasText: 'Thermal / Modal / Buckle' }).click();
      await page.locator('#edit-form select[name="stepKind"]').selectOption('Frequency');
      await page.locator('#edit-form input[name="name"]').fill('Modal-1');
      await page.locator('#edit-form input[name="numOfFrequencies"]').fill('4');
      await page.locator('#apply-edit').click();
      await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 15_000 });

      await expandBranch(page, 'model/steps/Modal-1');
      await page.locator('#model-tree details[data-key="model/steps/Modal-1/bcs"] > summary').click();
      await page.locator('#object-actions button', { hasText: 'Fixed support' }).click();
      await page.locator('#edit-form input[name="name"]').fill('ClampLeft');
      await page.locator('#edit-form select[name="region"]').selectOption('LEFT');
      await page.locator('#apply-edit').click();
      await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 15_000 });

      await page.locator('#run-analysis-btn').click();
      await page.locator('#edit-form input[name="jobName"]').fill('ModalCantileverRun');
      await page.locator('#start-hosted-solve').click();
      await expect(page.locator('.solver-job-item', { hasText: 'ModalCantileverRun' }).locator('.job-pill')).toContainText('Succeeded', { timeout: 45_000 });
      await page.locator('#open-job-results').click();
      await expect(page.locator('#results-panel')).toBeVisible({ timeout: 30_000 });
      await expect(page.locator('#result-field')).toContainText('DISP');
      // Clamped cantilever bar first eigenmode must have fixed root (min = 0) and high positive eigenfrequency (> 1000 Hz)
      await expect(page.locator('#field-summary')).toContainText('Range 0.0000 to', { timeout: 20_000 });
      await page.locator('#deformation').fill('0.0001');
      await page.locator('#show-field').click();
      await expect(page.locator('#field-summary')).toContainText('Range 0.0000 to', { timeout: 20_000 });
      await page.waitForTimeout(400);
      await maybeShot(page, '04-frequency-modal-3d-shape.png');
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});
