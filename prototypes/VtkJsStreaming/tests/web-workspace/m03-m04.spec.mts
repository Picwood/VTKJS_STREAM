import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

const TWO_HEX_INP = `*NODE, NSET=ALLNODES
1, 0, 0, 0
2, 1, 0, 0
3, 1, 1, 0
4, 0, 1, 0
5, 0, 0, 1
6, 1, 0, 1
7, 1, 1, 1
8, 0, 1, 1
9, 2, 0, 0
10, 2, 1, 0
11, 2, 0, 1
12, 2, 1, 1
*ELEMENT, TYPE=C3D8, ELSET=SOLID
1, 1, 2, 3, 4, 5, 6, 7, 8
2, 2, 9, 10, 3, 6, 11, 12, 7
*NSET, NSET=LEFT
1, 4, 5, 8
*NSET, NSET=RIGHT
9, 10, 11, 12
*ELSET, ELSET=TOP_EL
1, 2
*SURFACE, NAME=TOP_SURF, TYPE=ELEMENT
TOP_EL, S2
*SURFACE, NAME=END_SURF, TYPE=ELEMENT
2, S4
`;

const APPEND_COLLIDING_INP = `*NODE
1, 0, 2.2, 0
2, 1, 2.2, 0
3, 1, 3.2, 0
4, 0, 3.2, 0
5, 0, 2.2, 1
6, 1, 2.2, 1
7, 1, 3.2, 1
8, 0, 3.2, 1
*ELEMENT, TYPE=C3D8, ELSET=SOLID
1, 1, 2, 3, 4, 5, 6, 7, 8
*NSET, NSET=LEFT
1, 4, 5, 8
*SURFACE, NAME=TOP_SURF, TYPE=ELEMENT
SOLID, S2
`;

const INVERTED_PAIR_INP = `*NODE
1, 0, 0, 0
2, 1, 0, 0
3, 1, 1, 0
4, 0, 1, 0
5, 0, 0, 1
6, 1, 0, 1
7, 1, 1, 1
8, 0, 1, 1
9, 2, 0, 0
10, 3, 0, 0
11, 3, 1, 0
12, 2, 1, 0
13, 2, 0, -1
14, 3, 0, -1
15, 3, 1, -1
16, 2, 1, -1
*ELEMENT, TYPE=C3D8, ELSET=SOLID
1, 1, 2, 3, 4, 5, 6, 7, 8
2, 9, 10, 11, 12, 13, 14, 15, 16
`;

async function expandBranch(page: import('@playwright/test').Page, key: string): Promise<void> {
  const details = page.locator(`#model-tree details[data-key="${key}"]`);
  if ((await details.getAttribute('open')) === null) {
    await details.locator(':scope > summary').click();
  }
}

interface WorkspaceDiag {
  renderer: {
    parallelProjection: boolean;
    cameraDirection: number[];
    cameraParallelScale: number;
    selection: {
      item: string;
      selectedFaceCount: number;
      selectedIdCount: number;
      overlayActors: number;
      overlayPolyTuples: number;
      overlayLineTuples: number;
    };
  } | null;
  partVisibility: Record<string, boolean>;
  navMode: string;
  navAction: string;
  boxZoomActive: boolean;
  parallelProjection: boolean;
  hiddenParts: string[];
}

async function getDiagnostics(page: import('@playwright/test').Page): Promise<WorkspaceDiag> {
  return page.evaluate(() => (window as unknown as { __workspaceDiagnostics: () => WorkspaceDiag }).__workspaceDiagnostics());
}

test('M03/M04: filled-face surface selection, camera/nav/context-menu, tree visibility, append, CS, transform, quality & delete undo/redo', async ({ page }) => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'mustelem-pw-m03-m04-'));
  const baseInp = path.join(tmpDir, 'two-hex.inp');
  const appendInp = path.join(tmpDir, 'append-cube.inp');
  const invertedInp = path.join(tmpDir, 'inverted-pair.inp');
  fs.writeFileSync(baseInp, TWO_HEX_INP);
  fs.writeFileSync(appendInp, APPEND_COLLIDING_INP);
  fs.writeFileSync(invertedInp, INVERTED_PAIR_INP);

  const screenshotDir = process.env.M03_M04_SCREENSHOT_DIR || '';
  const snap = async (name: string) => {
    if (!screenshotDir) return;
    fs.mkdirSync(screenshotDir, { recursive: true });
    await page.screenshot({ path: path.join(screenshotDir, name), fullPage: false });
  };

  try {
    await page.goto('/workspace.html');
    await expect(page.locator('#empty-open')).toBeVisible();

    // 1. Import 2-element hex mesh with named surfaces.
    await page.locator('#empty-open').click();
    await page.locator('#import-file').setInputFiles(baseInp);
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#model-tree')).toContainText('TOP_SURF', { timeout: 15000 });
    await expect(page.locator('#web-viewport canvas')).toBeVisible({ timeout: 15000 });

    // 2. M03-T02 + user visual request: Select a Surface in Model Tree -> MUST render FILLED FACES (overlayPolyTuples > 0)!
    await expandBranch(page, 'model/mesh');
    await expandBranch(page, 'model/mesh/surfaces');
    await page.locator('#model-tree .tree-item-btn', { hasText: 'TOP_SURF' }).click();
    await expect.poll(async () => (await getDiagnostics(page)).renderer?.selection.overlayPolyTuples ?? 0, { timeout: 10000 }).toBeGreaterThan(0);
    const treeSurfDiag = await getDiagnostics(page);
    expect(treeSurfDiag.renderer?.selection.item).toBe('surface');
    expect(treeSurfDiag.renderer?.selection.selectedFaceCount).toBe(2);
    expect(treeSurfDiag.renderer?.selection.overlayActors).toBe(1);
    expect(treeSurfDiag.renderer?.selection.overlayPolyTuples).toBeGreaterThanOrEqual(4); // 2 quad faces = 4 filled triangles
    await snap('m03-selected-surface-filled-tree.png');

    // Open Edit Surface -> also renders filled faces in selection mode
    await page.locator('#object-actions button[data-action="surface-save"]').click();
    await expect(page.locator('#editor-drawer')).toBeVisible();
    await expect.poll(async () => (await getDiagnostics(page)).renderer?.selection.overlayPolyTuples ?? 0, { timeout: 10000 }).toBeGreaterThanOrEqual(4);
    await snap('m03-selected-surface-filled-editor.png');
    await page.locator('#editor-close').click();

    // 3. M03-T03: Camera presets (all 7 views), Ortho <-> Persp toggle, Box Zoom, Mustelem navigation & right-click menu.
    await page.locator('#camera').selectOption('front');
    const frontDir = (await getDiagnostics(page)).renderer!.cameraDirection;
    await page.locator('#camera').selectOption('right');
    const rightDir = (await getDiagnostics(page)).renderer!.cameraDirection;
    expect(Math.abs(frontDir[0]! - rightDir[0]!) + Math.abs(frontDir[2]! - rightDir[2]!)).toBeGreaterThan(0.5);
    await page.locator('#camera').selectOption('isometric');

    // Perspective / Orthographic toggle
    expect((await getDiagnostics(page)).renderer!.parallelProjection).toBe(true);
    await page.locator('#projection-toggle').click();
    expect((await getDiagnostics(page)).renderer!.parallelProjection).toBe(false);
    await expect(page.locator('#projection-toggle')).toHaveText('Persp');
    await page.locator('#projection-toggle').click();
    expect((await getDiagnostics(page)).renderer!.parallelProjection).toBe(true);

    // Box zoom drag
    const vpBox = (await page.locator('#web-viewport').boundingBox())!;
    const scaleBeforeBox = (await getDiagnostics(page)).renderer!.cameraParallelScale;
    await page.locator('#box-zoom-toggle').click();
    expect((await getDiagnostics(page)).boxZoomActive).toBe(true);
    await page.mouse.move(vpBox.x + vpBox.width * 0.35, vpBox.y + vpBox.height * 0.35);
    await page.mouse.down({ button: 'left' });
    await page.mouse.move(vpBox.x + vpBox.width * 0.65, vpBox.y + vpBox.height * 0.65, { steps: 5 });
    await page.mouse.up({ button: 'left' });
    expect((await getDiagnostics(page)).boxZoomActive).toBe(false);
    expect((await getDiagnostics(page)).renderer!.cameraParallelScale).toBeLessThan(scaleBeforeBox);
    await page.locator('#fit').click();

    // Mustelem navigation mode + drag outside viewport -> zero stuck drag!
    await page.locator('#nav-mode').selectOption('mustelem');
    await page.mouse.move(vpBox.x + vpBox.width * 0.5, vpBox.y + vpBox.height * 0.5);
    await page.mouse.down({ button: 'middle' });
    await page.mouse.move(vpBox.x + vpBox.width + 60, vpBox.y + vpBox.height * 0.5, { steps: 4 });
    await page.mouse.up({ button: 'middle' });
    expect((await getDiagnostics(page)).navAction).toBe('idle');

    // Clean right-click on viewport opens Viewport context menu
    await page.mouse.click(vpBox.x + vpBox.width * 0.5, vpBox.y + vpBox.height * 0.5, { button: 'right' });
    await expect(page.locator('#tree-context-menu')).toBeVisible();
    await expect(page.locator('#tree-context-menu')).toContainText('Fit model');
    await page.keyboard.press('Escape');
    await expect(page.locator('#tree-context-menu')).toBeHidden();

    // 4. M03-T01: Part visibility eye toggle in Model Tree (does not rewrite saved selections) + preserved tree expansion on reload.
    await expandBranch(page, 'model/mesh/parts');
    const eyeBtn = page.locator('#model-tree .tree-eye-btn').first();
    await eyeBtn.click();
    expect(Object.values((await getDiagnostics(page)).partVisibility)).toContain(false);
    await eyeBtn.click();
    expect(Object.values((await getDiagnostics(page)).partVisibility).every(Boolean)).toBe(true);

    // 5. M04-T03: Duplicate surface + Create Cylindrical Coordinate System under Features.
    await page.locator('#model-tree .tree-item-btn', { hasText: 'TOP_SURF' }).click();
    await page.locator('#object-actions button[data-action="surface-duplicate"]').click();
    await page.locator('#edit-form input[name="newName"]').fill('TOP_SURF_DUP');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#model-tree')).toContainText('TOP_SURF_DUP');

    await expandBranch(page, 'model/features');
    await page.locator('#model-tree details[data-key="model/features/coordinate-systems"] > summary .tree-add-btn').click();
    await page.locator('#edit-form input[name="name"]').fill('CS_Radial');
    await page.locator('#edit-form select[name="csType"]').selectOption('Cylindrical');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#model-tree')).toContainText('CS_Radial');

    // Reload browser page -> verify tree expansion & selected item survive reload!
    await page.reload();
    await expect(page.locator('#model-tree')).toContainText('CS_Radial', { timeout: 15000 });
    await expect(page.locator('#model-tree details[data-key="model/features"]')).toHaveAttribute('open', '');
    await expect(page.locator('#object-info')).toContainText('CS_Radial');

    // 6. M04-T01: Append colliding mesh via Mesh "+" menu -> remaps colliding names & adds second part.
    await page.locator('#model-tree details[data-key="model/mesh"] > summary .tree-add-btn').click();
    await page.locator('#tree-context-menu').getByRole('menuitem', { name: /Append mesh/ }).click();
    await page.locator('#append-mesh-file').setInputFiles(appendInp);
    await page.locator('#append-mesh-submit').click();
    await expect(page.locator('#append-report-box')).toContainText('Appended 8 nodes', { timeout: 15000 });
    await page.locator('#editor-close').click();
    await expect(page.locator('#project-summary')).toContainText('20 nodes · 3 elements');

    // 7. M04-T04: Transform (Translate + Copy) on a part.
    await expandBranch(page, 'model/mesh/parts');
    await page.locator('#model-tree details[data-key="model/mesh/parts"] .tree-item-btn').first().click();
    await page.locator('#object-actions button[data-action="mesh-transform"]').click();
    await page.locator('#edit-form input[name="copy"]').check();
    await page.locator('#edit-form input[name="dx"]').fill('0');
    await page.locator('#edit-form input[name="dy"]').fill('-2.5');
    await page.locator('#edit-form input[name="dz"]').fill('0');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#project-summary')).toContainText('32 nodes · 5 elements', { timeout: 15000 });
    await snap('m04-multi-part-append-and-copy.png');

    // 8. M04-T04: Import mesh with an inverted element, inspect Mesh Quality, highlight bad element, delete + Undo/Redo!
    await page.locator('#open-project').click();
    await page.locator('#import-file').setInputFiles(invertedInp);
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#project-summary')).toContainText('16 nodes · 2 elements', { timeout: 15000 });

    await page.locator('#model-tree details[data-key="model/mesh"] > summary .tree-add-btn').click();
    await page.locator('#tree-context-menu').getByRole('menuitem', { name: /Inspect mesh quality/ }).click();
    await expect(page.locator('#quality-highlight-bad')).toBeVisible({ timeout: 10000 });
    await page.locator('#quality-highlight-bad').click();
    await expect.poll(async () => (await getDiagnostics(page)).renderer?.selection.overlayPolyTuples ?? 0).toBeGreaterThan(0);
    await snap('m04-quality-bad-element-filled.png');

    // Delete bad element -> 1 element remaining
    await page.locator('#quality-delete-bad').click();
    await expect(page.locator('#project-summary')).toContainText('8 nodes · 1 elements', { timeout: 15000 });

    // Undo -> restores exact 2-element mesh
    await page.locator('#undo').click();
    await expect(page.locator('#project-summary')).toContainText('16 nodes · 2 elements', { timeout: 15000 });

    // Redo -> reapplies deletion cleanly
    await page.locator('#redo').click();
    await expect(page.locator('#project-summary')).toContainText('8 nodes · 1 elements', { timeout: 15000 });
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
