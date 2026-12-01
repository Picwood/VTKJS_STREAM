import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

function buildCantileverInp(): string {
  const nx = 6, ny = 2, nz = 2;
  const dx = 10, dy = 10, dz = 5;
  const lines: string[] = ['*HEADING', 'Playwright 03 Optimize Cantilever', '*NODE'];
  const grid = new Map<string, number>();
  let nid = 1;
  for (let k = 0; k <= nz; k++) {
    for (let j = 0; j <= ny; j++) {
      for (let i = 0; i <= nx; i++) {
        grid.set(`${i},${j},${k}`, nid);
        lines.push(`${nid}, ${(i * dx).toFixed(4)}, ${(j * dy).toFixed(4)}, ${(k * dz).toFixed(4)}`);
        nid++;
      }
    }
  }
  lines.push('*ELEMENT, TYPE=C3D8, ELSET=EALL');
  let eid = 1;
  const topElems: number[] = [];
  const rootElems: number[] = [];
  const tipElems: number[] = [];
  for (let k = 0; k < nz; k++) {
    for (let j = 0; j < ny; j++) {
      for (let i = 0; i < nx; i++) {
        const g = (a: number, b: number, c: number) => grid.get(`${a},${b},${c}`)!;
        lines.push(
          `${eid}, ${g(i, j, k)}, ${g(i + 1, j, k)}, ${g(i + 1, j + 1, k)}, ${g(i, j + 1, k)}, ` +
          `${g(i, j, k + 1)}, ${g(i + 1, j, k + 1)}, ${g(i + 1, j + 1, k + 1)}, ${g(i, j + 1, k + 1)}`,
        );
        if (k === nz - 1) {
          topElems.push(eid);
          if (i < 3) rootElems.push(eid);
          else tipElems.push(eid);
        }
        eid++;
      }
    }
  }
  const fixNodes: number[] = [];
  const tipNodes: number[] = [];
  for (let j = 0; j <= ny; j++) {
    for (let k = 0; k <= nz; k++) {
      fixNodes.push(grid.get(`0,${j},${k}`)!);
      tipNodes.push(grid.get(`${nx},${j},${k}`)!);
    }
  }
  lines.push('*NSET, NSET=NFIX', fixNodes.join(', '));
  lines.push('*NSET, NSET=NTIP', tipNodes.join(', '));
  lines.push('*ELSET, ELSET=ETOP', topElems.join(', '));
  lines.push('*ELSET, ELSET=EROOT', rootElems.join(', '));
  lines.push('*ELSET, ELSET=ETIP', tipElems.join(', '));
  lines.push('*SURFACE, NAME=TOP_SURF, TYPE=ELEMENT', 'ETOP, S2');
  lines.push('*SURFACE, NAME=SURF_ROOT, TYPE=ELEMENT', 'EROOT, S2');
  lines.push('*SURFACE, NAME=SURF_TIP, TYPE=ELEMENT', 'ETIP, S2');
  lines.push('*MATERIAL, NAME=STEEL', '*ELASTIC', '210000., 0.3');
  lines.push('*SOLID SECTION, ELSET=EALL, MATERIAL=STEEL');
  lines.push('*BOUNDARY', 'NFIX, 1, 3');
  lines.push('*STEP', '*STATIC', '*CLOAD');
  for (const n of tipNodes) lines.push(`${n}, 3, -200.0`);
  lines.push('*NODE FILE', 'U', '*EL FILE', 'S', '*END STEP');
  return lines.join('\n') + '\n';
}

test.describe('03 Optimize vertex-morphing thickness optimization browser workflow', () => {
  test('uploads INP, previews live 3D morph deformation, runs PARDISO optimization, views thickened FRD, verifies full history, exports INP, and checks 390px layout', async ({ page }) => {
    test.setTimeout(180_000);
    await page.setViewportSize({ width: 1440, height: 920 });

    const consoleErrors: string[] = [];
    const pageErrors: string[] = [];
    page.on('console', msg => { if (msg.type() === 'error') consoleErrors.push(msg.text()); });
    page.on('pageerror', err => pageErrors.push(err.message));

    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'optim-pw-'));
    const inpPath = path.join(tmpDir, 'cantilever-opt.inp');
    fs.writeFileSync(inpPath, buildCantileverInp(), 'utf8');

    try {
      await page.goto('/workspace.html');
      await expect(page.locator('#optimize-tab')).toBeVisible();

      // 1. Switch to 03 Optimize tab & upload INP directly
      await page.locator('#optimize-tab').click();
      await expect(page.locator('#optimize-panel')).toBeVisible();
      await expect(page.locator('#optimize-inp-upload')).toBeAttached();
      await page.locator('#optimize-inp-upload').setInputFiles(inpPath);

      await expect(page.locator('#optimize-root')).toContainText('Single-step *STATIC', { timeout: 30_000 });
      await expect(page.locator('#optimize-root')).toContainText('Solver ready');
      await page.locator('#optimize-surface-select').selectOption('TOP_SURF');
      await expect(page.locator('#optimize-surface-select')).toHaveValue('TOP_SURF');
      await expect(page.locator('#scene-counts')).toContainText('points', { timeout: 30_000 });

      // 2. Preview morph & test two-way (thickening + thinning) live 3D VTK.js vertex deformation slider
      await page.locator('#optimize-min-dt').fill('-1.5');
      await page.locator('#optimize-max-dt').fill('4.0');
      await page.locator('#optimize-preview-btn').click();
      await expect(page.locator('#optimize-preview-slider')).toBeVisible({ timeout: 20_000 });
      await expect(page.locator('#optimize-root')).toContainText('Active / Pinned ∂Γ');

      // Apply 100% thickening live 3D morph preview and verify VTK.js chunk points moved
      await page.locator('[data-preview-fraction="1"]').click();
      await expect(page.locator('#optimize-preview-dt-label')).toContainText('3D Preview Δt = 4');
      const movedDiag = await page.evaluate(() => {
        const fn = (window as unknown as { __workspaceDiagnostics?: () => { renderer?: { morphPreview?: { active: boolean; deltaT: number; movedPoints: number } } } }).__workspaceDiagnostics;
        return fn?.()?.renderer?.morphPreview ?? null;
      });
      expect(movedDiag).not.toBeNull();
      expect(movedDiag!.active).toBe(true);
      expect(movedDiag!.deltaT).toBeCloseTo(4.0, 4);
      expect(movedDiag!.movedPoints).toBeGreaterThan(0);

      // Apply negative thinning live 3D morph preview and verify Δt < 0
      await page.locator('[data-preview-preset="min"]').click();
      const thinDiag = await page.evaluate(() => {
        const fn = (window as unknown as { __workspaceDiagnostics?: () => { renderer?: { morphPreview?: { active: boolean; deltaT: number; movedPoints: number } } } }).__workspaceDiagnostics;
        return fn?.()?.renderer?.morphPreview ?? null;
      });
      expect(thinDiag).not.toBeNull();
      expect(thinDiag!.active).toBe(true);
      expect(thinDiag!.deltaT).toBeCloseTo(-1.5, 4);
      expect(thinDiag!.movedPoints).toBeGreaterThan(0);

      // Reset live preview to baseline 0
      await page.locator('[data-preview-fraction="0"]').click();
      const resetDiag = await page.evaluate(() => {
        const fn = (window as unknown as { __workspaceDiagnostics?: () => { renderer?: { morphPreview?: { active: boolean; deltaT: number; movedPoints: number } } } }).__workspaceDiagnostics;
        return fn?.()?.renderer?.morphPreview ?? null;
      });
      expect(resetDiag?.active).toBe(false);
      expect(resetDiag?.deltaT).toBe(0);

      // 2b. Multi-surface UI: add a 2nd surface, verify Independent/Coupled toggle & 2-slider preview
      await page.locator('#optimize-add-surface-btn').click();
      await expect(page.locator('#optimize-coupling-seg')).toBeVisible();
      await page.locator('#optimize-surface-select').selectOption('SURF_ROOT');
      await page.locator('#optimize-surface-select-1').selectOption('SURF_TIP');
      await page.locator('#optimize-preview-btn').click();
      await expect(page.locator('#optimize-preview-slider')).toBeVisible({ timeout: 20_000 });
      await expect(page.locator('#optimize-preview-slider-1')).toBeVisible({ timeout: 20_000 });

      // Remove 2nd surface and switch back to TOP_SURF for single-surface PARDISO run
      await page.locator('.opt-region-remove').nth(1).click();
      await page.locator('#optimize-surface-select').selectOption('TOP_SURF');
      await page.locator('#optimize-min-dt').fill('0');

      // 3. Configure criterion: uncheck default von Mises IP, enable 10% stiffness gain
      const critRows = page.locator('.opt-crit-row');
      await critRows.nth(0).locator('input[type="checkbox"]').uncheck();
      await critRows.nth(3).locator('input[type="checkbox"]').check();
      await critRows.nth(3).locator('input[type="number"]').fill('10');

      // 4. Start PARDISO optimization and wait for convergence
      await page.locator('#optimize-start-btn').click();
      await expect(page.locator('#optimize-root')).toContainText('Succeeded · PARDISO', { timeout: 60_000 });
      await expect(page.locator('.opt-chart-svg')).toBeVisible();
      await expect(page.locator('.opt-table tbody tr.opt-best-row')).toHaveCount(1);

      // 5. Open optimal morphed iteration FRD in 3D viewport
      await page.locator('.opt-table tbody tr.opt-best-row button').click();
      await expect(page.locator('#web-status')).toContainText('morphed 3D mesh', { timeout: 30_000 });

      // 6. Run Full-History Verification and confirm exact agreement
      await page.locator('#optimize-verify-btn').click();
      await expect(page.locator('.opt-verify-box')).toBeVisible({ timeout: 60_000 });
      await expect(page.locator('.opt-verify-box')).toContainText('0.000%');

      // 7. Export optimized .inp and verify verbatim non-*NODE cards
      const [download] = await Promise.all([
        page.waitForEvent('download'),
        page.locator('#optimize-export-btn').click(),
      ]);
      expect(download.suggestedFilename()).toMatch(/\.inp$/i);
      const savedPath = path.join(tmpDir, download.suggestedFilename());
      await download.saveAs(savedPath);
      const exportedText = fs.readFileSync(savedPath, 'utf8');
      expect(exportedText).toContain('*SURFACE, NAME=TOP_SURF, TYPE=ELEMENT');
      expect(exportedText).toContain('*SOLID SECTION, ELSET=EALL, MATERIAL=STEEL');

      // 8. Responsive check at 390px mobile viewport: no horizontal overflow
      await page.setViewportSize({ width: 390, height: 844 });
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
      expect(overflow).toBeLessThanOrEqual(1);

      expect(consoleErrors).toEqual([]);
      expect(pageErrors).toEqual([]);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});
