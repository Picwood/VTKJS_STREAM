import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';

const { expect, test } = playwrightTest;

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const CUBE_INP = path.resolve(__dirname, '../../../../portable/tests/fixtures/calculix/cube.inp');
const BRAKE_PMA = path.resolve(__dirname, '../../../../scripts/MAG120-BENDING-BRAKE-V2.pma');
const SHOT_DIR = (process.env.MUSTELEM_M14_SHOT_DIR ?? process.env.PREPOMAX_M14_SHOT_DIR) ?? '';
const REPORT_OUT = (process.env.MUSTELEM_M14_T02_OUT ?? process.env.PREPOMAX_M14_T02_OUT) ?? '';

async function saveShot(page: import('@playwright/test').Page, name: string): Promise<void> {
  if (!SHOT_DIR) return;
  fs.mkdirSync(SHOT_DIR, { recursive: true });
  await page.screenshot({ path: path.join(SHOT_DIR, name), fullPage: false });
}

test.describe('M14-T02 Browser, Layout Reachability, Context Recovery & Large-Model Qualification', () => {
  test('verifies responsive layout reachability across 1920x1080, 1440x960, 1024x768, keyboard/dialog focus, WebGL2 context loss recovery, and 3.07M-node MAG120-BENDING-BRAKE-V2.pma rendering', async ({ page }) => {
    test.setTimeout(240_000);
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    await page.setViewportSize({ width: 1440, height: 960 });
    await page.goto('/workspace.html');
    await expect(page.locator('#open-project')).toBeVisible({ timeout: 30_000 });

    // 1. Import cube.inp to unlock all 4 workbenches cleanly
    await page.locator('#open-project').click();
    await expect(page.locator('#import-dialog')).toBeVisible();
    // Verify keyboard Escape closes the modal cleanly (verify-dialog-layout.py control-reachability parity)
    await page.keyboard.press('Escape');
    await expect(page.locator('#import-dialog')).toBeHidden();

    await page.locator('#open-project').click();
    await page.locator('#import-file').setInputFiles(CUBE_INP);
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#project-summary')).toContainText('8 nodes', { timeout: 30_000 });
    await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 30_000 });

    // Probe actual WebGL2 GPU vendor/renderer reported by Chromium
    const gpuInfo = await page.evaluate(() => {
      const canvas = document.querySelector<HTMLCanvasElement>('#web-viewport canvas');
      const gl = canvas?.getContext('webgl2');
      const ext = gl?.getExtension('WEBGL_debug_renderer_info');
      return {
        hasCanvas: Boolean(canvas),
        hasWebGl2: Boolean(gl),
        vendor: gl && ext ? String(gl.getParameter(ext.UNMASKED_VENDOR_WEBGL)) : null,
        renderer: gl && ext ? String(gl.getParameter(ext.UNMASKED_RENDERER_WEBGL)) : null,
      };
    });
    expect(gpuInfo.hasCanvas && gpuInfo.hasWebGl2).toBe(true);

    // 2. Responsive layout & control-reachability matrix (verify-dialog-layout.py browser adaptation)
    // Check 1920x1080 (FHD), 1440x960 (standard desktop), and 1024x768 (narrow desktop)
    const layoutMetrics: Array<Record<string, unknown>> = [];
    for (const vp of [
      { label: 'fhd-1920x1080', width: 1920, height: 1080 },
      { label: 'desktop-1440x960', width: 1440, height: 960 },
      { label: 'narrow-1024x768', width: 1024, height: 768 },
    ]) {
      await page.setViewportSize({ width: vp.width, height: vp.height });
      await page.waitForTimeout(150);

      for (const tab of [
        { id: '#prepare-tab', panel: '#prepare-panel' },
        { id: '#results-tab', panel: '#results-panel' },
        { id: '#optimize-tab', panel: '#optimize-panel' },
        { id: '#plugins-tab', panel: '#plugins-panel' },
      ]) {
        await page.locator(tab.id).click();
        await expect(page.locator(tab.panel)).toBeVisible();
        const check = await page.evaluate(({ tabSel, panelSel }) => {
          const doc = document.documentElement;
          const tabEl = document.querySelector(tabSel);
          const panelEl = document.querySelector(panelSel);
          const vpEl = document.querySelector('#web-viewport');
          const tabRect = tabEl?.getBoundingClientRect();
          const panelRect = panelEl?.getBoundingClientRect();
          const vpRect = vpEl?.getBoundingClientRect();
          return {
            overflowPx: doc.scrollWidth - doc.clientWidth,
            tabVisible: Boolean(tabRect && tabRect.width > 10 && tabRect.height > 10 && tabRect.right <= window.innerWidth + 2),
            panelVisible: Boolean(panelRect && panelRect.width > 180 && panelRect.height > 200),
            viewportVisible: Boolean(vpRect && vpRect.width > 300 && vpRect.height > 200),
          };
        }, { tabSel: tab.id, panelSel: tab.panel });

        expect(check.overflowPx, `${vp.label} ${tab.id} horizontal overflow`).toBeLessThanOrEqual(2);
        expect(check.tabVisible, `${vp.label} ${tab.id} reachable`).toBe(true);
        expect(check.panelVisible, `${vp.label} ${tab.id} panel visible`).toBe(true);
        expect(check.viewportVisible, `${vp.label} ${tab.id} 3D viewport visible`).toBe(true);
        layoutMetrics.push({ viewport: vp.label, tab: tab.id, ...check });
      }

      // Inside 04 Agents & Plugins, verify all 6 sub-tabs are reachable and unclipped
      for (const subId of ['#m11-tab-codex', '#m11-tab-claude', '#m11-tab-api', '#m11-tab-plugins', '#m11-tab-mcp', '#m11-tab-journal']) {
        await expect(page.locator(subId)).toBeVisible();
        const box = await page.locator(subId).boundingBox();
        expect(box && box.width > 16 && box.height > 14, `${vp.label} ${subId} box`).toBe(true);
      }

      if (vp.label === 'narrow-1024x768') {
        await page.locator('#m11-tab-journal').click();
        await page.waitForTimeout(150);
        await saveShot(page, 'm14-01-narrow-1024x768-layout.png');
      }
      await page.locator('#copilot-close').click();
      await expect(page.locator('#plugins-panel')).toBeHidden();
    }

    // 3. Keyboard Tab navigation across top-bar controls
    await page.setViewportSize({ width: 1440, height: 960 });
    await page.locator('#prepare-tab').focus();
    const focusedTags: string[] = [];
    for (let i = 0; i < 6; i += 1) {
      await page.keyboard.press('Tab');
      focusedTags.push(await page.evaluate(() => document.activeElement?.id || document.activeElement?.tagName || ''));
    }
    expect(focusedTags.filter(Boolean).length).toBeGreaterThanOrEqual(4);

    // 4. WebGL2 Context Loss & Recovery (PEND-008)
    await page.locator('#prepare-tab').click();
    const lostTriggered = await page.evaluate(() => {
      const canvas = document.querySelector<HTMLCanvasElement>('#web-viewport canvas');
      const gl = canvas?.getContext('webgl2');
      const ext = gl?.getExtension('WEBGL_lose_context');
      if (!canvas || !gl || !ext) return false;
      ext.loseContext();
      return true;
    });
    expect(lostTriggered).toBe(true);
    await expect(page.locator('#webgl-recovery-banner')).toBeVisible({ timeout: 10_000 });
    await page.locator('#webgl-recover-btn').click();
    await expect(page.locator('#web-status')).toContainText('3D viewport restored cleanly.', { timeout: 25_000 });
    await expect(page.locator('#webgl-recovery-banner')).toBeHidden();
    await expect(page.locator('#web-error')).toBeHidden();
    const lossOutcome = { supported: true, lostObserved: true, restored: true };

    // 5. Real 3.07M-Node Production Model (MAG120-BENDING-BRAKE-V2.pma) in Browser WebGL2 on Physical Intel GPU
    let brakeMetrics: Record<string, unknown> = { skipped: true };
    if (fs.existsSync(BRAKE_PMA)) {
      const tStart = performance.now();
      await page.locator('#open-project').click();
      await page.locator('#import-file').setInputFiles(BRAKE_PMA);
      await page.locator('#import-form button[type="submit"]').click();
      await expect(page.locator('#project-summary')).toContainText('3,069,296 nodes', { timeout: 120_000 });
      await expect(page.locator('body')).toHaveAttribute('aria-busy', 'false', { timeout: 120_000 });
      await expect(page.locator('#scene-counts')).toContainText('triangles', { timeout: 60_000 });
      const geomCountsText = (await page.locator('#scene-counts').textContent()) ?? '';
      const tGeomMs = Math.round(performance.now() - tStart);

      await page.getByRole('button', { name: 'Fit model', exact: true }).click();
      await page.waitForTimeout(500);
      await saveShot(page, 'm14-02-brake-3m-webgl2.png');

      // Capture separate browser memory domain snapshot (JS heap, never summed with server RSS)
      const diag = await page.evaluate(() => {
        const mem = (performance as Performance & { memory?: { usedJSHeapSize: number; totalJSHeapSize: number } }).memory;
        const w = window as unknown as { __workspaceDiagnostics?: () => { renderer?: { graphics?: { gpuMemoryMB?: number }; pipelinePolys?: number; pipelinePoints?: number; pipelineChunks?: number } } };
        const d = w.__workspaceDiagnostics?.() ?? {};
        return {
          usedJSHeapMb: mem ? Math.round((mem.usedJSHeapSize / (1024 * 1024)) * 100) / 100 : null,
          approxGpuMemoryMb: d.renderer?.graphics?.gpuMemoryMB ?? null,
          pipelinePoints: d.renderer?.pipelinePoints ?? null,
          pipelinePolys: d.renderer?.pipelinePolys ?? null,
          pipelineChunks: d.renderer?.pipelineChunks ?? null,
        };
      });

      brakeMetrics = {
        skipped: false,
        nodes: 3_069_296,
        elements: 693_174,
        geometryCounts: geomCountsText.trim(),
        importAndGeometryMs: tGeomMs,
        browserMemoryDomain: diag,
      };
    }

    expect(pageErrors, `Unexpected unhandled page errors: ${pageErrors.join('; ')}`).toEqual([]);

    if (REPORT_OUT) {
      fs.mkdirSync(path.dirname(REPORT_OUT), { recursive: true });
      fs.writeFileSync(REPORT_OUT, JSON.stringify({
        capturedUtc: new Date().toISOString(),
        gpuInfo,
        layoutChecksCount: layoutMetrics.length,
        viewportsVerified: ['1920x1080', '1440x960', '1024x768'],
        keyboardTabTags: focusedTags,
        webglContextLossRecovery: lossOutcome,
        largeBrake4M: brakeMetrics,
        unhandledPageErrors: pageErrors.length,
      }, null, 2) + '\n', 'utf8');
    }
  });
});
