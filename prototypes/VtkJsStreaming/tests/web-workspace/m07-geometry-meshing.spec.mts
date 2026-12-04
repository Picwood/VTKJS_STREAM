import fs from 'node:fs';
import path from 'node:path';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

const MODELS_DIR = '/home/flopipo/prepomac/APIs/Python/Test_Scripts/Models';
const STEP_FIXTURE = path.join(MODELS_DIR, 'L_bracket_r.step');
const GRID4_FIXTURE = path.join(MODELS_DIR, 'sweep_grid4.brep');
const SHOT_DIR = (process.env.MUSTELEM_M07_SHOT_DIR ?? process.env.PREPOMAX_M07_SHOT_DIR) ?? '';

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

interface WorkspaceDiag {
  renderer: {
    selection: {
      item: string;
      selectedFaceCount: number;
      overlayActors: number;
      overlayPolyTuples: number;
    };
  };
}

test.describe('M07 geometry operations and Gmsh mesher browser workflow', () => {
  test.skip(!fs.existsSync(STEP_FIXTURE) || !fs.existsSync(GRID4_FIXTURE), 'Local CAD fixtures are not present.');

  test('imports STEP CAD, highlights filled CAD face, shows honest capabilities, refines face, splits solid, meshes structured C3D20 hex and supports Undo', async ({ page }) => {
    test.setTimeout(180_000);
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto('/workspace.html');
    await expect(page.locator('#open-project')).toBeVisible();

    // 1. Upload L_bracket_r.step through the Import dialog and verify CAD meshing options appear dynamically
    await page.locator('#open-project').click();
    await expect(page.locator('#import-cad-options')).toBeHidden();
    await page.locator('#import-file').setInputFiles(STEP_FIXTURE);
    await expect(page.locator('#import-cad-options')).toBeVisible();
    await page.locator('#import-mesh-max').fill('15');
    await page.locator('#import-mesh-algo').selectOption('Delaunay');
    await page.locator('#import-form button[type="submit"]').click();

    await expect(page.locator('#model-tree details[data-key="model/geometry"]')).toBeVisible({ timeout: 30_000 });
    await expect(page.locator('#web-status')).toContainText('CAD geometry imported and meshed with Gmsh');

    // 2. Expand Geometry -> CAD Faces and click a CAD face to verify crisp filled-face viewport highlight
    await expandBranch(page, 'model/geometry');
    await expandBranch(page, 'model/geometry/faces');
    const firstFaceBtn = page.locator('#model-tree .tree-item-btn[data-key^="model/geometry/faces/"]').first();
    await firstFaceBtn.click();
    await expect.poll(async () => {
      const diag = await page.evaluate(() => (window as unknown as { __workspaceDiagnostics?: () => WorkspaceDiag }).__workspaceDiagnostics?.());
      return diag?.renderer?.selection.overlayPolyTuples ?? 0;
    }, { timeout: 10_000 }).toBeGreaterThan(0);
    await maybeShot(page, '01-step-cad-face-highlight.png');

    // 3. Open Geometry Metadata & Capabilities card and verify honest Gmsh/OCC available vs Netgen/MMG blocked badges
    await page.locator('#model-tree .tree-item-btn[data-key="model/geometry/source"]').dblclick();
    await expect(page.locator('#editor-drawer')).toBeVisible();
    await expect(page.locator('#editor-fields')).toContainText('L_bracket_r.step (STEP)');
    await expect(page.locator('#editor-fields')).toContainText('Gmsh (OpenCASCADE)');
    await expect(page.locator('#editor-fields')).toContainText('Available');
    await expect(page.locator('#editor-fields')).toContainText('Unavailable (blocked)');
    await maybeShot(page, '02-geometry-metadata-capabilities.png');

    // 4. Click "Remesh…" shortcut from metadata card -> refine CAD face with 2nd-order HXT
    await page.locator('#editor-fields button', { hasText: 'Remesh…' }).click();
    await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'geometry-remesh');
    await page.locator('#edit-form select[name="algorithm"]').selectOption('Hxt');
    await page.locator('#edit-form select[name="order"]').selectOption('2');
    await page.locator('#edit-form input[name="useFaceSize"]').check();
    await page.locator('#edit-form input[name="faceMeshSize"]').fill('5');
    await page.locator('#edit-form input[name="faceTransition"]').fill('20');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 45_000 });
    await expect(page.locator('#web-status')).toContainText('C3D10');
    await maybeShot(page, '03-remeshed-cad-face-refinement.png');

    // 5. Open Split / Edit CAD card -> SplitByPlane -> verify CAD Volumes becomes 2 conformal parts
    await page.locator('#model-tree details[data-key="model/geometry"] > summary').click({ button: 'right' });
    await page.locator('#tree-context-menu button', { hasText: 'Split, boolean, repair' }).click();
    await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'geometry-edit');
    await page.locator('#edit-form button', { hasText: 'Mid X plane' }).click();
    await page.locator('#apply-edit').click();
    await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 45_000 });
    await expect(page.locator('#web-status')).toContainText('2 vol');
    await expandBranch(page, 'model/geometry/volumes');
    await expect(page.locator('#model-tree .tree-item-btn[data-key^="model/geometry/volumes/"]')).toHaveCount(2);
    await maybeShot(page, '04-cad-split-two-volumes.png');

    // 6. Undo restores 1-volume revision cleanly
    await page.locator('#undo').click();
    await expect(page.locator('#model-tree .tree-item-btn[data-key^="model/geometry/volumes/"]')).toHaveCount(1, { timeout: 20_000 });

    // 7. Import 4-block sweep_grid4.brep with Structured Transfinite Hex (2nd order C3D20)
    await page.locator('#open-project').click();
    await page.locator('#import-file').setInputFiles(GRID4_FIXTURE);
    await expect(page.locator('#import-cad-options')).toBeVisible();
    await page.locator('#import-mesh-max').fill('10');
    await page.locator('#import-mesh-order').selectOption('2');
    await page.locator('#import-mesh-structured').check();
    await expect(page.locator('#import-mesh-divs-wrap')).toBeVisible();
    await page.locator('#import-mesh-divs').fill('3');
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#web-status')).toContainText('32 solid elements', { timeout: 30_000 });
    await expandBranch(page, 'model/geometry');
    await expandBranch(page, 'model/geometry/volumes');
    await expect(page.locator('#model-tree .tree-item-btn[data-key^="model/geometry/volumes/"]')).toHaveCount(4);
    await maybeShot(page, '05-structured-hex-c3d20.png');
  });
});
