import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';

const { test, expect } = playwrightTest;
const project = (process.env.MUSTELEM_BRAKE_PMA ?? process.env.MUSTELEM_BRAKE_PMA);
const reference = (process.env.MUSTELEM_BRAKE_REFERENCE ?? process.env.MUSTELEM_BRAKE_REFERENCE);
const expectPrepared = (process.env.MUSTELEM_BRAKE_EXPECT_PREPARED ?? process.env.MUSTELEM_BRAKE_EXPECT_PREPARED);
const cube = fileURLToPath(new URL('../../../../portable/tests/fixtures/calculix/cube.inp', import.meta.url));

test('cancel a staged brake import, then open the PMA and display its stress field', async ({ page }, info) => {
  test.skip(!project, 'Set MUSTELEM_BRAKE_PMA to the large brake results archive.');
  test.setTimeout(180_000);
  const status = page.locator('#web-status');
  const upload = async (file: string) => {
    await page.getByRole('button', { name: 'Open / import', exact: true }).click();
    await page.locator('#import-file').setInputFiles(file);
    await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  };
  // Large XHR uploads can evict their responses from Chromium's inspector
  // cache. Observe the parsed response in the actual browser instead.
  await page.addInitScript(() => {
    const NativeRequest = XMLHttpRequest;
    window.XMLHttpRequest = class extends NativeRequest {
      constructor() {
        super();
        this.addEventListener('load', () => {
          if (this.status === 200 && this.responseURL.endsWith('/api/workspace/import') && this.response?.readOnly)
            document.documentElement.dataset.importResultAccess = JSON.stringify(this.response.resultAccess);
        });
      }
    };
  });
  await page.goto('/');
  await expect(status).toContainText('Workspace ready');
  await upload(cube);
  await expect(status).toHaveText(/Project opened|Supported model data imported/, { timeout: 30_000 });
  await expect(page.locator('#scene-counts')).toContainText('8 points');

  await upload(project!);
  await expect(status).toContainText('Validating project', { timeout: 30_000 });
  await page.locator('#stop-upload').click();
  await expect(status).toHaveText('Import cancelled.', { timeout: 30_000 });
  await expect(page.locator('#revision')).toHaveText('Revision 1');
  await expect(page.locator('#scene-counts')).toContainText('8 points');

  const start = performance.now();
  const importRequest = page.waitForRequest(request => request.url().endsWith('/api/workspace/import'));
  await upload(project!);
  const reply = await (await importRequest).response();
  expect(reply?.ok()).toBe(true);
  const importedAt = performance.now();
  await expect(page.locator('html')).toHaveAttribute('data-import-result-access', /.+/, { timeout: 30_000 });
  const resultAccess = JSON.parse((await page.locator('html').getAttribute('data-import-result-access'))!);
  expect(resultAccess.indexed).toBe(true);
  if (expectPrepared !== undefined) {
    expect(resultAccess.usedPreparedResults).toBe(expectPrepared === '1');
  }
  await expect(status).toContainText('Project opened for viewing', { timeout: 60_000 });
  const geometryAt = performance.now();
  await expect(page.locator('#revision')).toHaveText('Revision 2 · Read-only');
  await expect(page.locator('#project-summary')).toContainText('4,592,568 nodes');
  await expect(page.locator('#prepare-tab')).toBeDisabled();
  await expect(page.locator('#scene-counts')).toContainText('1,480,898 triangles');
  const denied = await page.request.post('/api/workspace/edit', {
    headers: { 'X-Workspace-Request': '1', 'If-Match': '2' }, data: { action: 'material-add', name: 'INVALID' },
  });
  expect(denied.status()).toBe(409);

  const field = page.locator('#result-field option').filter({ hasText: 'STRESS · MISES · step 1, inc 4' });
  await page.locator('#result-field').selectOption((await field.getAttribute('value'))!);
  await page.locator('#deformation').fill('1');
  await page.evaluate(() => performance.clearResourceTimings());
  const sceneReply = page.waitForResponse(response => response.url().endsWith('/api/workspace/scene'));
  const manifestReply = page.waitForResponse(response => response.url().endsWith('/manifest'));
  const fieldStart = performance.now();
  await page.locator('#show-field').click();
  expect((await sceneReply).ok()).toBe(true);
  const sceneAt = performance.now();
  const manifest = await (await manifestReply).json();
  await expect(status).toHaveText('Result field displayed.', { timeout: 60_000 });
  const fieldAt = performance.now();
  const browser = await page.evaluate(async (sceneId: string) => {
    await new Promise<void>(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve())));
    const entries = performance.getEntriesByType('resource') as PerformanceResourceTiming[];
    const publication = entries.find(entry => new URL(entry.name).pathname === '/api/workspace/scene');
    const resources = entries.filter(entry => new URL(entry.name).pathname.startsWith(`/api/v1/scenes/${sceneId}/resources/`));
    if (!publication || !resources.length) throw new Error('Missing resource timings for the stress scene.');
    const lastResource = Math.max(...resources.map(entry => entry.responseEnd));
    const gl = document.querySelector<HTMLCanvasElement>('#web-viewport canvas')?.getContext('webgl2');
    const gpu = gl?.getExtension('WEBGL_debug_renderer_info');
    return {
      webGlRenderer: gl && gpu ? String(gl.getParameter(gpu.UNMASKED_RENDERER_WEBGL)) : null,
      resourceCount: resources.length,
      resourceBytes: resources.reduce((total, entry) => total + entry.encodedBodySize, 0),
      publicationMilliseconds: publication.responseEnd - publication.startTime,
      publicationToLastResourceMilliseconds: lastResource - publication.responseEnd,
      lastResourceToSettledFrameMilliseconds: performance.now() - lastResource,
    };
  }, manifest.sceneId);
  expect(browser.resourceCount).toBe(manifest.resources.length);
  if ((process.env.MUSTELEM_BRAKE_HARDWARE ?? process.env.MUSTELEM_BRAKE_HARDWARE) === '1') {
    expect(browser.webGlRenderer).toBeTruthy();
    expect(browser.webGlRenderer).not.toMatch(/swiftshader|software|llvmpipe|softpipe/i);
  }
  await expect(page.locator('#scene-counts')).toContainText('1,428,456 triangles');
  await expect(page.locator('.scalar-legend')).toContainText('MISES');
  await expect(page.locator('#web-error')).toBeHidden();
  if (reference) {
    const expected = JSON.parse(await readFile(reference, 'utf8'));
    const resources = manifest.resources.map((item: { semantic: string; byteLength: number; sha256: string }) =>
      `${item.semantic}/${item.byteLength}/${item.sha256}`).sort();
    expect(resources).toEqual(expected.RenderedResources);
  }
  await info.attach('large-pma-timings', { contentType: 'application/json', body: JSON.stringify({
    importMilliseconds: importedAt - start,
    firstGeometryMilliseconds: geometryAt - start,
    scenePublicationMilliseconds: sceneAt - fieldStart,
    fieldMilliseconds: fieldAt - fieldStart,
    resultAccess,
    browser,
  }) });

  await page.locator('#undo').click();
  await expect(status).toHaveText('Restored project revision 3.', { timeout: 30_000 });
  await expect(page.locator('#scene-counts')).toContainText('8 points');
  await expect(page.locator('#prepare-tab')).toBeEnabled();
});
