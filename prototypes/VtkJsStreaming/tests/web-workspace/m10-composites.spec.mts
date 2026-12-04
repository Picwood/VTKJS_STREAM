import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const FIXTURE_PATH = path.resolve(__dirname, '../../../../scripts/fixtures/composite_shells.inp');
const SHOT_DIR = (process.env.MUSTELEM_M10_SHOT_DIR ?? process.env.PREPOMAX_M10_SHOT_DIR) ?? '';

async function saveShot(page: import('@playwright/test').Page, name: string): Promise<void> {
  if (!SHOT_DIR) return;
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  await page.screenshot({ path: path.join(SHOT_DIR, name), fullPage: false });
}

async function selectFieldMatching(page: import('@playwright/test').Page, pattern: RegExp): Promise<string> {
  const select = page.locator('#result-field');
  await expect(async () => {
    const texts = await select.locator('option').allTextContents();
    expect(texts.some(t => pattern.test(t))).toBe(true);
  }).toPass({ timeout: 20_000 });
  const options = await select.locator('option').evaluateAll(els =>
    els.map(e => ({ value: (e as HTMLOptionElement).value, text: e.textContent ?? '' })));
  const match = options.find(o => pattern.test(o.text));
  expect(match, `No result field matching ${pattern}`).toBeTruthy();
  await select.selectOption(match!.value);
  await page.locator('#show-field').click();
  await expect(page.locator('#field-summary')).toContainText('Range', { timeout: 20_000 });
  return match!.text;
}

test.describe('M10 composites & material orientations WebGL2 workflow', () => {
  test('shell S8R import, lamina/strength, [0/90]s composite layup, 3D fiber glyphs, hosted CalculiX, ply stresses, Tsai-Wu failure, ply-layer solo isolation, and discrete orientations XML', async ({ page }) => {
    test.setTimeout(180_000);
    await page.setViewportSize({ width: 1440, height: 960 });
    expect(fs.existsSync(FIXTURE_PATH), `Missing fixture ${FIXTURE_PATH}`).toBe(true);

    await page.goto('/workspace.html');
    await expect(page.locator('#open-project')).toBeVisible();

    // 1. Import composite_shells.inp (138 nodes, 32 S8R elements, 3 shell parts)
    await page.locator('#open-project').click();
    await page.locator('#import-file').setInputFiles(FIXTURE_PATH);
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#project-summary')).toContainText('138 nodes', { timeout: 30_000 });
    await expect(page.locator('#m10-composites-panel')).toBeVisible({ timeout: 20_000 });
    await expect(page.locator('#m10-shell-badge')).toContainText('3 shell', { timeout: 15_000 });

    // Confirm 3D fiber glyphs rendered in WebGL2 and import/scene publication completed
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 30_000 });
    await expect(async () => {
      const diag = await page.evaluate(() => (window as unknown as { __workspaceDiagnostics: () => { composites?: { hasShellMesh: boolean; glyphsVisible: boolean; triadCount: number } } }).__workspaceDiagnostics());
      expect(diag.composites?.hasShellMesh).toBe(true);
      expect(diag.composites?.glyphsVisible).toBe(true);
      expect((diag.composites?.triadCount ?? 0)).toBeGreaterThanOrEqual(8);
    }).toPass({ timeout: 20_000 });

    // 2. Author ElasticLamina 'Ply' & CompositeStrength through UI forms
    await page.locator('#m10-lam-name').fill('Ply');
    await page.locator('#m10-lam-e1').fill('140000');
    await page.locator('#m10-lam-e2').fill('10000');
    await page.locator('#m10-lam-nu12').fill('0.3');
    await page.locator('#m10-lam-g12').fill('5000');
    await page.locator('#m10-lam-g13').fill('5000');
    await page.locator('#m10-lam-g23').fill('3333.333333');
    await page.locator('#m10-lam-rho').fill('1.6e-9');
    await page.locator('#m10-lam-submit').click();
    await expect(page.locator('#m10-lamina-list')).toContainText('Ply', { timeout: 15_000 });
    await expect(page.locator('#m10-lamina-list')).toContainText('ρ=1.6e-9', { timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });

    await page.locator('#m10-str-mat').selectOption('Ply');
    await page.locator('#m10-str-submit').click();
    await expect(page.locator('#m10-strength-list')).toContainText('Ply · Strength', { timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });

    // 3. Remove auto-generated default shell sections, then author [0.5/0°, 0.5/90°]s Laminate_Plate + orientation via UI
    while (await page.locator('#m10-sections-list button.danger').count() > 0) {
      await page.locator('#m10-sections-list button.danger').first().click();
      await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
      await page.waitForTimeout(150);
    }

    await page.locator('#m10-comp-name').fill('Laminate_Plate');
    await page.locator('#m10-comp-region').selectOption('ElementSetName:PLATE');
    await page.locator('#m10-comp-sym').check();
    await page.locator('#m10-comp-layers').fill('0.5, Ply, 0\n0.5, Ply, 90');
    await page.locator('#m10-comp-submit').click();
    await expect(page.locator('#m10-sections-list')).toContainText('Laminate_Plate [0° / 90°]s', { timeout: 15_000 });
    await expect(page.locator('#m10-shell-parts-list')).toContainText('mass=0.000016000', { timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });

    // Add MaterialOrientation via UI and verify 3D fiber glyphs + screenshot 1
    await page.locator('#m10-orient-card > summary').click();
    await page.locator('#m10-ori-name').fill('Plate_Ori');
    await page.locator('#m10-ori-region').selectOption('ElementSetName:PLATE');
    await page.locator('#m10-ori-density').fill('100');
    await page.locator('#m10-ori-submit').click();
    await expect(page.locator('#m10-orient-list')).toContainText('Plate_Ori', { timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
    await page.waitForTimeout(400);
    await saveShot(page, 'm10-01-shell-mesh-and-fiber-glyphs.png');

    // 4. Complete model setup (Iso shells on INCLINED/CYLINDER + Test_Result_Composite.py BCs) using session API
    await page.evaluate(async () => {
      const getWs = async () => (await fetch('/api/workspace', { headers: { 'X-Workspace-Request': '1' }, credentials: 'same-origin' })).json();
      const apiPost = async (url: string, body: unknown) => {
        const ws = await getWs();
        const resp = await fetch(url, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', 'X-Workspace-Request': '1', 'If-Match': String(ws.revision) },
          credentials: 'same-origin',
          body: JSON.stringify(body),
        });
        if (!resp.ok) throw new Error(`${url} failed (${resp.status}): ${await resp.text()}`);
        return resp.json();
      };

      // Add Shell_Inclined and Shell_Cylinder with default ELASTIC material
      await apiPost('/api/workspace/composites/shell-section/add', {
        name: 'Shell_Inclined', materialName: 'ELASTIC', regionType: 'ElementSetName', regionName: 'INCLINED', thickness: '1',
      });
      await apiPost('/api/workspace/composites/shell-section/add', {
        name: 'Shell_Cylinder', materialName: 'ELASTIC', regionType: 'ElementSetName', regionName: 'CYLINDER', thickness: '1',
      });

      const createNset = async (name: string, ids: number[]) => {
        const ws = await getWs();
        await apiPost('/api/workspace/commands/nodeset/create', {
          operationId: crypto.randomUUID(), expectedRevision: ws.revision, name, nodeIds: ids.join(','),
        });
      };
      await createNset('NS_LEFT', [1, 4, 8, 25, 28]);
      await createNset('NS_RIGHT', [19, 20, 22, 35, 36]);
      await createNset('NS_ORIGIN', [1]);
      await createNset('NS_PLATE', Array.from({ length: 37 }, (_, i) => i + 1));
      await createNset('NS_OTHER', Array.from({ length: 101 }, (_, i) => i + 38));

      const addDispBc = async (name: string, region: string, u1: number | null, u2: number | null, u3: number | null) => {
        const dofs = [u1, u2, u3, null, null, null].map(v =>
          v === null ? { mode: 'Free', value: null } : v === 0 ? { mode: 'Fixed', value: null } : { mode: 'Prescribed', value: v });
        await apiPost('/api/workspace/edit', {
          action: 'boundary-add', step: 'load-1', name, boundaryKind: 'DisplacementRotation', region, dofs,
        });
      };
      await addDispBc('BC_Left', 'NS_LEFT', 0, null, null);
      await addDispBc('BC_Right', 'NS_RIGHT', 0.1, null, null);
      await addDispBc('BC_Origin', 'NS_ORIGIN', null, 0, null);
      await addDispBc('BC_PlateZ', 'NS_PLATE', null, null, 0);
      await apiPost('/api/workspace/edit', { action: 'boundary-add', step: 'load-1', name: 'BC_Other', boundaryKind: 'Fixed', region: 'NS_OTHER' });
    });
    await page.locator('#refresh').click();
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
    await expect(page.locator('#run-analysis-btn')).toBeEnabled({ timeout: 15_000 });

    // 5. Run real hosted CalculiX solve via UI and open results
    await page.locator('#run-analysis-btn').click();
    await expect(page.locator('#editor-drawer')).toBeVisible();
    await page.locator('#edit-form input[name="jobName"]').fill('Composite_Laminate_Solve');
    await page.locator('#start-hosted-solve').click();
    await expect(page.locator('.solver-job-item', { hasText: 'Composite_Laminate_Solve' }).locator('.job-pill')).toContainText('Succeeded', { timeout: 60_000 });
    await expect(page.locator('#open-job-results')).toBeVisible({ timeout: 15_000 });
    await page.locator('#open-job-results').click();
    await expect(page.locator('#web-status')).toContainText('Solver results attached and displayed in 3D.', { timeout: 30_000 });
    await expect(page.locator('#results-panel')).toBeVisible();
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });

    // 6. Verify Composite Ply Layers card shows 4 expanded plies (Layer-1..4)
    await expect(page.locator('#m10-ply-layers-card')).toBeVisible({ timeout: 20_000 });
    await expect(page.locator('#m10-ply-layers-list')).toContainText('L1 · 0°');
    await expect(page.locator('#m10-ply-layers-list')).toContainText('L2 · 90°');
    await expect(page.locator('#m10-ply-layers-list')).toContainText('L3 · 90°');
    await expect(page.locator('#m10-ply-layers-list')).toContainText('L4 · 0°');

    // 7. Create PLY (material_axes), PLANE (shell_plane_stress), and TW (composite_failure: TsaiWu) via M09/M10 UI
    await page.locator('#m09-derived-fields-card > summary').click();

    await page.locator('#m09-df-name').fill('PLY');
    await page.locator('#m09-df-kind').selectOption('material_axes');
    await page.locator('#m09-df-field').fill('STRESS');
    await page.locator('#m09-df-submit').click();
    await expect(page.locator('#m09-derived-fields-list')).toContainText('PLY', { timeout: 20_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });

    await selectFieldMatching(page, /^PLY\s*·\s*S11/i);
    await expect(page.locator('#field-stats')).toContainText('140', { timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });
    await page.waitForTimeout(350);
    await saveShot(page, 'm10-02-ply-stress-s11.png');

    await page.locator('#m09-df-name').fill('TW');
    await page.locator('#m09-df-kind').selectOption('composite_failure');
    await page.locator('#m09-df-field').fill('STRESS');
    await page.locator('#m09-df-criterion').selectOption('TsaiWu');
    await page.locator('#m09-df-submit').click();
    await expect(page.locator('#m09-derived-fields-list')).toContainText('TW', { timeout: 20_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });

    await selectFieldMatching(page, /^TW\s*·\s*FAILURE_INDEX/i);
    await expect(page.locator('#field-stats')).toContainText('NaN', { timeout: 15_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 15_000 });

    // 8. Isolate Layer 2 (90° ply) via Solo button and verify VTK.js part visibility!
    const layer2Solo = page.locator('#m10-ply-layers-list button[data-ply-solo$="_Layer-2"]');
    await expect(layer2Solo).toBeVisible();
    await layer2Solo.click();
    await expect(async () => {
      const diag = await page.evaluate(() => (window as unknown as { __workspaceDiagnostics: () => { partVisibility: Record<string, boolean> } }).__workspaceDiagnostics());
      const entries = Object.entries(diag.partVisibility);
      const l1 = entries.find(([k]) => k.endsWith('_Layer-1'));
      const l2 = entries.find(([k]) => k.endsWith('_Layer-2'));
      expect(l1?.[1]).toBe(false);
      expect(l2?.[1]).toBe(true);
    }).toPass({ timeout: 10_000 });
    await page.waitForTimeout(350);
    await saveShot(page, 'm10-03-tsai-wu-ply-layer2-solo.png');
    await page.locator('#m10-ply-show-all').click();

    // 9. Switch back to Prepare and verify Discrete Orientations XML import + GUI-only inventory
    await page.locator('#prepare-tab').click();
    await page.locator('#m10-discrete-card > summary').click();
    await page.locator('#m10-disc-region').selectOption('ElementSetName:PLATE');
    await page.locator('#m10-disc-mat').selectOption('Ply');
    await page.locator('#m10-disc-sample').click();
    await page.locator('#m10-disc-submit').click();
    await expect(page.locator('#m10-disc-report')).toContainText('Mapped 8 shell elems', { timeout: 15_000 });
    await expect(page.locator('#m10-gui-inventory')).toContainText('implemented_web');
    await expect(page.locator('#m10-gui-inventory')).toContainText('deferred_gui_only');
    await page.waitForTimeout(350);
    await saveShot(page, 'm10-04-discrete-xml-zones.png');
  });
});
