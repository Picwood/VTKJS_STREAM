import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import playwrightTest, { type Page } from '../../src/client/node_modules/@playwright/test/index.js';
const { test, expect } = playwrightTest;
const fixtures = fileURLToPath(new URL('../../../../portable/tests/fixtures/calculix/', import.meta.url));

/** Ensure a collapsible tree branch (<details data-key="...">) is open. */
async function expandBranch(page: Page, key: string): Promise<void> {
  const details = page.locator(`#model-tree details[data-key="${key}"]`);
  if ((await details.getAttribute('open')) === null) {
    await details.locator(':scope > summary').click();
  }
}

/** Click the inline "+" create button on a collection branch. */
async function clickCollectionAdd(page: Page, key: string): Promise<void> {
  await page.locator(`#model-tree summary[data-key="${key}"] .tree-add-btn`).click();
}

/** Open a right-click context menu on a tree leaf button and choose a menuitem. */
async function chooseItemContextAction(page: Page, itemName: string, menuLabel: string): Promise<void> {
  await page.locator('#model-tree').getByRole('button', { name: itemName, exact: true }).click({ button: 'right' });
  await expect(page.locator('#tree-context-menu')).toBeVisible();
  await page.locator('#tree-context-menu').getByRole('menuitem', { name: menuLabel, exact: true }).click();
}

/** Select a leaf item in the tree and click one of its contextual inspector buttons. */
async function clickItemAction(page: Page, itemName: string, actionKind: string): Promise<void> {
  await page.locator('#model-tree').getByRole('button', { name: itemName, exact: true }).click();
  await page.locator(`#object-actions button[data-action="${actionKind}"]`).click();
}

/** Select a step branch in the tree and click one of its contextual inspector buttons. */
async function clickStepAction(page: Page, stepName: string, actionKind: string): Promise<void> {
  await page.locator(`#model-tree summary[data-key="model/steps/${encodeURIComponent(stepName)}"]`).click();
  await page.locator(`#object-actions button[data-action="${actionKind}"]`).click();
}

test('prepare a model, download input and inspect external results in the browser', async ({ page }, testInfo) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  // Verify the global action dropdown and permanent right sidebar are gone.
  await expect(page.locator('#edit-action')).toHaveCount(0);
  await expect(page.locator('#editor-drawer')).toBeHidden();

  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  const cube = (await readFile(fixtures + 'cube.inp', 'utf8')).split('*MATERIAL')[0]!;
  await page.locator('#import-file').setInputFiles({ name: 'cube-mesh.inp', mimeType: 'application/octet-stream', buffer: Buffer.from(cube) });
  await page.locator('#import-e').fill('1000');
  await page.locator('#import-nu').fill('0');
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Project opened');
  await expect(page.locator('#web-viewport canvas')).toHaveCount(1);
  await expect(page.locator('#scene-counts')).toContainText('8 points');
  const refreshSceneRequests: string[] = [];
  const trackScene = (request: { url(): string }) => {
    if (request.url().endsWith('/api/workspace/scene')) refreshSceneRequests.push(request.url());
  };
  page.on('request', trackScene);
  await page.locator('#camera').selectOption('top');
  await page.locator('#refresh').click();
  await expect(page.locator('#web-status')).toHaveText('Workspace refreshed.');
  expect(refreshSceneRequests).toEqual([]);
  await expect(page.locator('#camera')).toHaveValue('top');
  await expect(page.locator('#web-viewport canvas')).toHaveCount(1);
  page.off('request', trackScene);

  // Double-click material in the tree to open the floating non-modal editor directly.
  await page.locator('#model-tree').getByRole('button', { name: 'ELASTIC', exact: true }).dblclick();
  await expect(page.locator('#editor-drawer')).toBeVisible();
  await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'material-save');
  await page.locator('#editor-fields input[name=e]').fill('2000');
  const commandResponse = page.waitForResponse(response => response.url().endsWith('/api/workspace/commands/material'));
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  const command = await (await commandResponse).json();
  expect(command.receipt.kind).toBe('material.elastic.patch/1');
  expect(command.receipt.sourceRevision).toBe(1);
  expect(command.receipt.committedRevision).toBe(2);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 2');
  await expect(page.locator('#editor-drawer')).toBeHidden();
  const materialId = command.receipt.materialId;

  // Use right-click context menu on the material to rename it.
  await chooseItemContextAction(page, 'ELASTIC', 'Rename material');
  await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'material-rename');
  await page.locator('#editor-fields input[name=newName]').fill('Browser-alloy');
  const renameResponse = page.waitForResponse(response => response.url().endsWith('/api/workspace/commands/material/rename'));
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  const rename = await (await renameResponse).json();
  expect(rename.receipt.materialId).toBe(materialId);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 3');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Browser-alloy', exact: true })).toBeVisible();

  const downloadPromise = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Export CalculiX input' }).click();
  const download = await downloadPromise;
  expect(download.suggestedFilename()).toBe('analysis-r3.inp');
  const deck = await readFile((await download.path())!, 'utf8');
  expect(deck).toContain('2000');
  expect(deck).toContain('Material=Browser-alloy');

  await page.getByRole('button', { name: '02 Results', exact: true }).click();
  await page.locator('#result-file').setInputFiles(fixtures + 'cube.frd');
  await expect(page.locator('#web-status')).toContainText('External results attached');
  const field = await page.locator('#result-field option').filter({ hasText: 'DISP · U1' }).first().getAttribute('value');
  expect(field).not.toBeNull();
  await page.locator('#result-field').selectOption(field!);
  await page.locator('#deformation').fill('100');
  await page.getByRole('button', { name: 'Display selected field' }).click();
  await expect(page.locator('#web-status')).toHaveText('Result field displayed.');
  await expect(page.locator('#field-summary')).toContainText('0.0010000');
  await expect(page.locator('.scalar-legend')).toBeVisible();
  await page.locator('#camera').selectOption('front');
  await page.locator('#scalar-colors').uncheck();
  await expect(page.locator('.scalar-legend')).toBeHidden();
  await page.locator('#scalar-colors').check();
  await expect(page.locator('.scalar-legend')).toBeVisible();
  const alternate = await page.locator('#result-field option').filter({ hasText: 'STRESS · S11' }).first().getAttribute('value');
  expect(alternate).not.toBeNull();
  const canvas = page.locator('#web-viewport canvas');
  await canvas.evaluate(element => element.setAttribute('data-reuse-check', 'original'));
  const fieldResources: string[] = [];
  const trackResource = (request: { url(): string }) => {
    if (request.url().includes('/resources/')) fieldResources.push(request.url());
  };
  page.on('request', trackResource);
  await page.locator('#result-field').selectOption(alternate!);
  await page.getByRole('button', { name: 'Display selected field' }).click();
  await expect(page.locator('.scalar-legend')).toContainText('S11');
  page.off('request', trackResource);
  expect(fieldResources).toHaveLength(1);
  await expect(canvas).toHaveAttribute('data-reuse-check', 'original');
  await page.getByRole('button', { name: 'Fit model', exact: true }).click();
  await page.screenshot({ path: '/tmp/prepomax-web-workspace.png' });
  await testInfo.attach('web-results-workspace', { body: await page.screenshot(), contentType: 'image/png' });
  await page.setViewportSize({ width: 390, height: 844 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await expect(page.locator('#web-error')).toBeHidden();
  expect(errors).toEqual([]);
});

test('create, assign and remove an unused material through shared commands', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  const cube = (await readFile(fixtures + 'cube.inp', 'utf8')).split('*MATERIAL')[0]!;
  await page.locator('#import-file').setInputFiles({ name: 'cube.inp', mimeType: 'application/octet-stream', buffer: Buffer.from(cube) });
  await page.locator('#import-e').fill('1000');
  await page.locator('#import-nu').fill('0');
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Project opened');

  // Click inline "+" on Materials collection to create a material.
  await clickCollectionAdd(page, 'model/materials');
  await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'material-add');
  await page.locator('#editor-fields input[name=name]').fill('Browser-new');
  await page.locator('#editor-fields input[name=e]').fill('500');
  await page.locator('#editor-fields input[name=nu]').fill('.2');
  const createResponse = page.waitForResponse(response => response.url().endsWith('/api/workspace/commands/material/create'));
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  const created = await (await createResponse).json();
  expect(created.receipt.kind).toBe('material.elastic.create/1');
  await expect(page.locator('#web-status')).toContainText('Saved model revision 2');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Browser-new', exact: true })).toBeVisible();

  // Assign new material via the Sections branch.
  await expandBranch(page, 'model/sections');
  const firstSection = await page.locator('#model-tree details[data-key="model/sections"] .tree-item-btn').first().textContent();
  await clickItemAction(page, firstSection!, 'section-assign');
  await page.locator('#editor-fields select[name=region]').selectOption('Browser-new');
  const assignResponse = page.waitForResponse(response => response.url().endsWith('/api/workspace/commands/material/assign'));
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  const assigned = await (await assignResponse).json();
  expect(assigned.receipt.materialId).toBe(created.receipt.materialId);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 3');

  // Assigned material cannot be removed; drawer disables Apply and explains why.
  await clickItemAction(page, 'Browser-new', 'material-remove');
  await expect(page.locator('#apply-edit')).toBeDisabled();
  await expect(page.locator('#editor-fields')).toContainText('assigned to a section');
  // Escape dismisses the floating editor cleanly.
  await page.keyboard.press('Escape');
  await expect(page.locator('#editor-drawer')).toBeHidden();

  // Reassign section back to ELASTIC, then remove Browser-new.
  await clickItemAction(page, firstSection!, 'section-assign');
  await page.locator('#editor-fields select[name=region]').selectOption('ELASTIC');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 4');

  await chooseItemContextAction(page, 'Browser-new', 'Remove unused material');
  const removeResponse = page.waitForResponse(response => response.url().endsWith('/api/workspace/commands/material/remove'));
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  const removed = await (await removeResponse).json();
  expect(removed.receipt.kind).toBe('material.remove-unused/1');
  expect(removed.receipt.materialId).toBe(created.receipt.materialId);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 5');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Browser-new', exact: true })).toHaveCount(0);
  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 6');
  const restored = await (await page.request.get('/api/workspace')).json();
  expect(restored.materialIdentities.find((item: { name: string }) => item.name === 'Browser-new').id).toBe(created.receipt.materialId);
  await page.locator('#redo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 7');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Browser-new', exact: true })).toHaveCount(0);
  await expect(page.locator('#web-error')).toBeHidden();
});

test('create, rename, deactivate and remove a solid section through shared commands', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  const cube = (await readFile(fixtures + 'cube.inp', 'utf8')).split('*MATERIAL')[0]!;
  await page.locator('#import-file').setInputFiles({ name: 'cube.inp', mimeType: 'application/octet-stream', buffer: Buffer.from(cube) });
  await page.locator('#import-e').fill('1000');
  await page.locator('#import-nu').fill('0');
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Project opened');
  const apply = async (path: string) => {
    const response = page.waitForResponse(item => item.url().endsWith('/api/workspace/commands/section/' + path));
    await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
    return (await response).json();
  };

  await clickCollectionAdd(page, 'model/sections');
  await page.locator('#editor-fields input[name=name]').fill('Browser-section');
  const created = await apply('create');
  expect(created.receipt.kind).toBe('section.solid.create/1');
  await expect(page.locator('#web-status')).toContainText('Saved model revision 2');

  // Sections branch is collapsed by default; expand it and keep it open across refreshes.
  await expandBranch(page, 'model/sections');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Browser-section', exact: true })).toHaveCount(1);
  await clickItemAction(page, 'Browser-section', 'section-rename');
  await page.locator('#editor-fields input[name=newName]').fill('Browser-renamed');
  const renamed = await apply('rename');
  expect(renamed.receipt.sectionId).toBe(created.receipt.sectionId);
  expect(renamed.receipt.previousName).toBe('Browser-section');
  await expect(page.locator('#web-status')).toContainText('Saved model revision 3');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Browser-renamed', exact: true })).toHaveCount(1);

  await clickItemAction(page, 'Browser-renamed', 'section-active');
  await expect(page.locator('#editor-fields select[name=active]')).toHaveValue('Inactive');
  const deactivated = await apply('active');
  expect(deactivated.receipt.command.active).toBe(false);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 4');
  const inactive = await (await page.request.get('/api/workspace')).json();
  expect(inactive.sections.find((item: { id: string }) => item.id === created.receipt.sectionId).active).toBe(false);

  await clickItemAction(page, 'Browser-renamed', 'section-remove');
  const removed = await apply('remove');
  expect(removed.receipt.sectionId).toBe(created.receipt.sectionId);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 5');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Browser-renamed', exact: true })).toHaveCount(0);
  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 6');
  const restored = await (await page.request.get('/api/workspace')).json();
  expect(restored.sectionIdentities.find((item: { name: string }) => item.name === 'Browser-renamed').id).toBe(created.receipt.sectionId);
  await expect(page.locator('#web-error')).toBeHidden();
});

test('select mesh nodes in the viewport and apply them to a node set', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  const cube = (await readFile(fixtures + 'cube.inp', 'utf8')).split('*MATERIAL')[0]!;
  await page.locator('#import-file').setInputFiles({ name: 'cube.inp', mimeType: 'application/octet-stream', buffer: Buffer.from(cube) });
  await page.locator('#import-e').fill('1000');
  await page.locator('#import-nu').fill('0');
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Project opened');
  const total = (await (await page.request.get('/api/workspace')).json()).summary.nodes as number;
  await page.locator('#camera').selectOption('front');

  await clickCollectionAdd(page, 'model/mesh/node-sets');
  const count = page.locator('#selection-count');
  await expect(count).toHaveText('0 nodes selected');
  const box = (await page.locator('#web-viewport').boundingBox())!;
  const centre = { x: box.x + box.width / 2, y: box.y + box.height / 2 };

  // Real pointer events on the rendered mesh with non-modal floating editor open.
  await page.mouse.click(centre.x, centre.y);
  await expect(count).toHaveText('1 node selected');
  await page.locator('#selection-mode').selectOption('face');
  await page.mouse.click(centre.x, centre.y);
  await expect(count).toHaveText('4 nodes selected');
  await page.locator('#selection-mode').selectOption('part');
  await page.keyboard.down('Shift');
  await page.mouse.click(centre.x, centre.y);
  await page.keyboard.up('Shift');
  await expect(count).toHaveText(`${total} nodes selected`);
  await page.locator('#selection-undo').click();
  await expect(count).toHaveText('4 nodes selected');
  await page.keyboard.down('Control');
  await page.mouse.click(centre.x, centre.y);
  await page.keyboard.up('Control');
  await expect(count).toHaveText('0 nodes selected');

  await page.locator('#selection-all').click();
  await expect(count).toHaveText(`${total} nodes selected`);
  await page.mouse.click(box.x + 6, box.y + 6);
  await expect(page.locator('#web-status')).toContainText('No mesh under the pointer');
  await expect(count).toHaveText(`${total} nodes selected`);

  // Rectangle selection queries the whole mesh and must not rotate the camera.
  await page.locator('#selection-clear').click();
  await page.locator('#selection-mode').selectOption('node');
  await page.locator('#selection-by-rectangle').check();
  await page.mouse.move(box.x + box.width * .05, box.y + box.height * .05);
  await page.mouse.down();
  await page.mouse.move(centre.x, centre.y, { steps: 4 });
  await expect(page.locator('#mesh-rectangle')).toBeVisible();
  await page.mouse.move(box.x + box.width * .95, box.y + box.height * .95, { steps: 4 });
  await page.mouse.up();
  await expect(count).toHaveText(`${total} nodes selected`);
  await expect(page.locator('#mesh-rectangle')).toBeHidden();
  await page.locator('#selection-by-rectangle').uncheck();
  await page.mouse.click(centre.x, centre.y);
  await expect(count).toHaveText('1 node selected');

  await page.locator('#selection-invert').click();
  await expect(count).toHaveText(`${total - 1} nodes selected`);
  await page.locator('#selection-ids').fill('1:3');
  await page.locator('#selection-ids-replace').click();
  await expect(count).toHaveText('3 nodes selected');
  await page.locator('#selection-ids').fill('999999');
  await page.locator('#selection-ids-add').click();
  await expect(page.locator('#web-error')).toContainText('Unknown mesh node');
  await expect(count).toHaveText('3 nodes selected');

  await expect(page.locator('#mesh-edges')).toBeChecked();
  let sceneRequests = 0;
  page.on('request', request => { if (request.url().endsWith('/api/workspace/scene')) sceneRequests += 1; });
  await page.locator('#web-viewport canvas').first().evaluate(canvas => { (canvas as HTMLElement).dataset.kept = 'yes'; });
  await page.locator('#editor-fields input[name=name]').fill('Picked-set');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 2');
  expect(sceneRequests).toBe(0);
  await expect(page.locator('#web-viewport canvas[data-kept=yes]')).toHaveCount(1);
  const saved = await (await page.request.get('/api/workspace')).json();
  const pickedId = saved.nodeSets.find((set: { name: string }) => set.name === 'Picked-set').id;
  expect(saved.summary.nodeSets).toContain('Picked-set');
  expect((await (await page.request.get('/api/workspace/mesh-selection/nodes/set?name=Picked-set')).json()).ids).toEqual([1, 2, 3]);

  // Edit Picked-set from the tree.
  await expandBranch(page, 'model/mesh/node-sets');
  await clickItemAction(page, 'Picked-set', 'nodeset-save');
  await expect(count).toHaveText('3 nodes selected');
  await page.locator('#selection-ids').fill('3');
  await page.locator('#selection-ids-remove').click();
  await expect(count).toHaveText('2 nodes selected');
  await page.locator('#editor-fields input[name=newName]').fill('Picked-renamed');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 3');
  const edited = await (await page.request.get('/api/workspace')).json();
  expect(edited.nodeSets.find((set: { name: string }) => set.name === 'Picked-renamed').id).toBe(pickedId);
  expect(edited.summary.nodeSets).toContain('Picked-renamed');
  expect(edited.summary.nodeSets).not.toContain('Picked-set');
  expect((await (await page.request.get('/api/workspace/mesh-selection/nodes/set?name=Picked-renamed')).json()).ids).toEqual([1, 2]);

  // Element sets via inline "+".
  await clickCollectionAdd(page, 'model/mesh/element-sets');
  await expect(count).toHaveText('0 elements selected');
  await page.locator('#selection-mode').selectOption('face');
  await page.mouse.click(centre.x, centre.y);
  const elementsTotal = edited.summary.elements as number;
  await expect(count).toHaveText(elementsTotal === 1 ? '1 element selected' : /[1-9]\d* elements? selected/);
  await page.locator('#editor-fields input[name=name]').fill('Picked-elements');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 4');
  const withElements = await (await page.request.get('/api/workspace')).json();
  const pickedElementId = withElements.elementSets.find((set: { name: string }) => set.name === 'Picked-elements').id;
  expect(withElements.elementSets.map((item: { name: string }) => item.name)).toContain('Picked-elements');

  // Surfaces via inline "+".
  await clickCollectionAdd(page, 'model/mesh/surfaces');
  await expect(count).toHaveText('0 faces selected');
  await expect(page.locator('#selection-ids')).toBeHidden();
  await page.locator('#selection-mode').selectOption('face');
  await page.mouse.click(centre.x, centre.y);
  await expect(count).toHaveText(/^[1-9]\d* faces? selected$/);
  const pickedFaces = Number((await count.textContent())!.split(' ')[0]);
  await page.locator('#selection-mode').selectOption('part');
  await page.keyboard.down('Shift');
  await page.mouse.click(centre.x, centre.y);
  await page.keyboard.up('Shift');
  await expect(count).not.toHaveText(`${pickedFaces} ${pickedFaces === 1 ? 'face' : 'faces'} selected`);
  await page.locator('#selection-undo').click();
  await expect(count).toHaveText(`${pickedFaces} ${pickedFaces === 1 ? 'face' : 'faces'} selected`);
  await page.locator('#editor-fields input[name=name]').fill('Picked-surface');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 5');
  const withSurface = await (await page.request.get('/api/workspace')).json();
  expect(withSurface.surfaces).toContainEqual(expect.objectContaining({ name: 'Picked-surface', type: 'Element', faces: pickedFaces }));
  const pickedSurfaceId = withSurface.surfaces.find((item: { name: string }) => item.name === 'Picked-surface').id;

  await expandBranch(page, 'model/mesh/surfaces');
  await clickItemAction(page, 'Picked-surface', 'surface-save');
  await expect(count).toHaveText(`${pickedFaces} ${pickedFaces === 1 ? 'face' : 'faces'} selected`);
  await page.locator('#editor-close').click();
  await expect(page.locator('#web-error')).toBeHidden();
  expect(errors).toEqual([]);

  await clickItemAction(page, 'Picked-renamed', 'nodeset-remove');
  const removedResponse = page.waitForResponse(response => response.url().endsWith('/api/workspace/commands/nodeset/remove'));
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  const removed = await (await removedResponse).json();
  expect(removed.receipt.nodeSetId).toBe(pickedId);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 6');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Picked-renamed', exact: true })).toHaveCount(0);
  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 7');
  const restoredSet = await (await page.request.get('/api/workspace')).json();
  expect(restoredSet.nodeSets.find((set: { name: string }) => set.name === 'Picked-renamed').id).toBe(pickedId);
  await page.locator('#redo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 8');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Picked-renamed', exact: true })).toHaveCount(0);

  await expandBranch(page, 'model/mesh/element-sets');
  await clickItemAction(page, 'Picked-elements', 'elementset-save');
  await expect(count).toHaveText('1 element selected');
  await page.locator('#editor-fields input[name=newName]').fill('Picked-elements-renamed');
  const updateElement = page.waitForResponse(response => response.url().endsWith('/api/workspace/commands/elementset/update'));
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  const updateReply = await updateElement;
  expect(updateReply.request().postDataJSON().elementIds).toBeUndefined();
  expect((await updateReply.json()).receipt.elementSetId).toBe(pickedElementId);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 9');

  await clickItemAction(page, 'Picked-elements-renamed', 'elementset-remove');
  const removeElement = page.waitForResponse(response => response.url().endsWith('/api/workspace/commands/elementset/remove'));
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  expect((await (await removeElement).json()).receipt.elementSetId).toBe(pickedElementId);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 10');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Picked-elements-renamed', exact: true })).toHaveCount(0);
  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 11');
  const restoredElement = await (await page.request.get('/api/workspace')).json();
  expect(restoredElement.elementSets.find((set: { name: string }) => set.name === 'Picked-elements-renamed').id).toBe(pickedElementId);
  await page.locator('#redo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 12');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Picked-elements-renamed', exact: true })).toHaveCount(0);

  await clickItemAction(page, 'Picked-surface', 'surface-save');
  await expect(count).toHaveText(`${pickedFaces} ${pickedFaces === 1 ? 'face' : 'faces'} selected`);
  await page.locator('#editor-fields input[name=newName]').fill('Picked-surface-renamed');
  const surfaceUpdate = page.waitForResponse(response => response.url().endsWith('/api/workspace/commands/surface/update'));
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  const surfaceReply = await surfaceUpdate;
  expect(surfaceReply.request().postDataJSON().faceIds).toBeUndefined();
  expect((await surfaceReply.json()).receipt.surfaceId).toBe(pickedSurfaceId);
  await expect(page.locator('#web-status')).toContainText('Saved model revision 13');

  await clickItemAction(page, 'Picked-surface-renamed', 'surface-remove');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 14');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Picked-surface-renamed', exact: true })).toHaveCount(0);
  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 15');
  const restoredSurface = await (await page.request.get('/api/workspace')).json();
  expect(restoredSurface.surfaces.find((item: { name: string }) => item.name === 'Picked-surface-renamed').id).toBe(pickedSurfaceId);
  await page.locator('#redo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 16');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Picked-surface-renamed', exact: true })).toHaveCount(0);
});

test('import a flat analysis deck and show skipped INP features', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  const cube = await readFile(fixtures + 'cube.inp');
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  await page.locator('#import-file').setInputFiles({ name: 'analysis.inp', mimeType: 'application/octet-stream', buffer: cube });
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Supported model data imported');
  await expect(page.locator('#import-report')).toBeVisible();
  await expect(page.locator('#import-warnings')).toContainText('*NODE PRINT');
  const imported = await (await page.request.get('/api/workspace')).json();
  expect(imported.materials).toContainEqual(expect.objectContaining({ name: 'ELASTIC', youngsModulus: 1000, poissonsRatio: 0 }));
  expect(imported.sections).toContainEqual(expect.objectContaining({ material: 'ELASTIC', region: 'SOLID' }));
  expect(imported.steps).toContainEqual(expect.objectContaining({ name: 'Step-1', boundaries: 2, loads: 1 }));
  expect(imported.forces).toContainEqual(expect.objectContaining({ region: 'RIGHT', f1: .25 }));
  await expect(page.locator('#scene-counts')).toContainText('8 points');
  await expect(page.locator('#web-error')).toBeHidden();
});

test('import an Abaqus static history with inherited and reset conditions', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  const deck = await readFile(fileURLToPath(new URL('../../../../tests/parity/fixtures/static-history-abaqus.inp', import.meta.url)));
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  await page.locator('#import-dialect').selectOption('Abaqus');
  await page.locator('#import-file').setInputFiles({ name: 'history.inp', mimeType: 'application/octet-stream', buffer: deck });
  const request = page.waitForRequest(request => request.url().endsWith('/api/workspace/import'));
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  expect((await request).headers()['x-inp-history-dialect']).toBe('Abaqus');
  await expect(page.locator('#web-status')).toContainText('Supported model data imported');
  const imported = await (await page.request.get('/api/workspace')).json();
  expect(imported.steps.map((step: { name: string; boundaries: number; loads: number }) => [step.name, step.boundaries, step.loads])).toEqual([
    ['Load', 2, 1], ['Hold', 2, 1], ['Increase', 2, 2], ['Release', 2, 0],
  ]);
  for (const name of ['Load', 'Hold', 'Increase', 'Release']) {
    await expect(page.locator('#model-tree').getByText(name, { exact: true })).toBeVisible();
  }
  await expect(page.locator('#scene-counts')).toContainText('8 points');
  await expect(page.locator('#web-error')).toBeHidden();
});

test('import tabular amplitudes and retain their links in downloaded solver input', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  const deck = await readFile(fileURLToPath(new URL('../../../../tests/parity/fixtures/amplitude-total.inp', import.meta.url)));
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  await page.locator('#import-dialect').selectOption('Abaqus');
  await page.locator('#import-file').setInputFiles({ name: 'amplitude.inp', mimeType: 'application/octet-stream', buffer: deck });
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Supported model data imported');
  await expandBranch(page, 'model/amplitudes');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'Pulse', exact: true })).toBeVisible();
  await expect(page.locator('#import-warnings')).not.toContainText('*AMPLITUDE');
  const imported = await (await page.request.get('/api/workspace')).json();
  expect(imported.steps.map((step: { name: string; loads: number }) => [step.name, step.loads])).toEqual([
    ['Load', 1], ['Hold', 1], ['Reload', 1],
  ]);
  const exported = await (await page.request.get('/api/workspace/download/input')).text();
  expect(exported).toContain('*Amplitude, Name=Pulse, Time=Total time');
  expect(exported.toLowerCase().match(/amplitude=pulse/g)).toHaveLength(6);
  await expect(page.locator('#scene-counts')).toContainText('8 points');
  await expect(page.locator('#web-error')).toBeHidden();
});

test('edit supports through the tree with free, prescribed and fixed modes and undo', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  const deck = await readFile(fileURLToPath(new URL('../../../../tests/parity/fixtures/support-edit.inp', import.meta.url)));
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  await page.locator('#import-file').setInputFiles({ name: 'support.inp', mimeType: 'application/octet-stream', buffer: deck });
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Supported model data imported');
  const sceneRequests: string[] = [];
  page.on('request', request => { if (request.url().endsWith('/api/workspace/scene')) sceneRequests.push(request.url()); });

  await expandBranch(page, 'model/steps/Pull');
  await expandBranch(page, 'model/steps/Pull/bcs');
  await clickItemAction(page, 'Displacement_rotation-1', 'boundary-save');
  await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'boundary-save');
  await expect(page.locator('#editor-fields')).toContainText('Amplitude: Ramp');
  await page.locator('#editor-fields [name=newName]').fill('Clamp');
  await page.locator('#editor-fields [name=region]').selectOption('RIGHT');
  await page.locator('#editor-fields [name=dofValue0]').fill('.0002');
  await page.locator('#editor-fields [name=dofMode1]').selectOption('Prescribed');
  await page.locator('#editor-fields [name=dofValue1]').fill('.003');
  await page.locator('#editor-fields [name=dofMode1]').selectOption('Free');
  await page.locator('#editor-fields [name=dofMode3]').selectOption('Prescribed');
  await page.locator('#editor-fields [name=dofValue3]').fill('.125');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 2');
  let current = await (await page.request.get('/api/workspace')).json();
  expect(current.supports[0]).toMatchObject({ name: 'Clamp', region: 'RIGHT', amplitude: 'Ramp', active: true,
    dofs: [{ mode: 'Prescribed', value: .0002 }, { mode: 'Free', value: null }, { mode: 'Free', value: null }, { mode: 'Prescribed', value: .125 }, { mode: 'Free', value: null }, { mode: 'Free', value: null }] });
  expect(sceneRequests).toEqual([]);

  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 3');
  current = await (await page.request.get('/api/workspace')).json();
  expect(current.supports[0].name).toBe('Displacement_rotation-1');
  await page.locator('#redo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 4');
  sceneRequests.length = 0;

  await clickItemAction(page, 'Clamp', 'boundary-rename');
  await page.locator('#editor-fields [name=newName]').fill('Renamed-support');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 5');

  await clickItemAction(page, 'Renamed-support', 'boundary-remove');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 6');
  current = await (await page.request.get('/api/workspace')).json();
  expect(current.supports.map((item: { name: string }) => item.name)).toEqual(['Displacement_rotation-2']);
  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 7');
  sceneRequests.length = 0;

  // Click inline "+" on BCs collection (opens create menu with Displacement / Fixed choices).
  await clickCollectionAdd(page, 'model/steps/Pull/bcs');
  await page.locator('#tree-context-menu').getByRole('menuitem', { name: 'Create displacement / rotation support', exact: true }).click();
  await page.locator('#editor-fields [name=name]').fill('UI-support');
  await page.locator('#editor-fields [name=dofMode0]').selectOption('Fixed');
  await page.getByRole('button', { name: 'Apply to model', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 8');
  current = await (await page.request.get('/api/workspace')).json();
  expect(current.supports.find((item: { name: string }) => item.name === 'UI-support').dofs[0]).toEqual({ mode: 'Fixed', value: null });
  expect(sceneRequests).toEqual([]);
  await expect(page.locator('#web-error')).toBeHidden();
});

test('author amplitudes, preview curves, assign conditions and repair renamed links', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  const deck = await readFile(fileURLToPath(new URL('../../../../tests/parity/fixtures/amplitude-edit.inp', import.meta.url)));
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  await page.locator('#import-file').setInputFiles({ name: 'curves.inp', mimeType: 'application/octet-stream', buffer: deck });
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Supported model data imported');
  const sceneRequests: string[] = [];
  page.on('request', request => { if (request.url().endsWith('/api/workspace/scene')) sceneRequests.push(request.url()); });
  const fields = page.locator('#editor-fields');

  // Create tabular amplitude via Amplitudes "+" menu.
  await clickCollectionAdd(page, 'model/amplitudes');
  await page.locator('#tree-context-menu').getByRole('menuitem', { name: 'Create tabular amplitude', exact: true }).click();
  await fields.locator('[name=name]').fill('Browser-ramp');
  await fields.locator('[name=shiftX]').fill('.125');
  await fields.locator('[name=shiftY]').fill('.25');
  await fields.locator('[name=amplitudeRows]').fill('0,0\n.5,1\n1,.25');
  await expect(fields.getByRole('img', { name: 'Amplitude curve preview' })).toBeVisible();
  await expect(fields.locator('polyline')).toHaveAttribute('points', /.+/);
  await expect(fields).toContainText('3 points');
  await page.locator('#apply-edit').click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 2');

  await expandBranch(page, 'model/amplitudes');
  await clickItemAction(page, 'Browser-ramp', 'amplitude-save');
  await expect(fields.locator('[name=amplitudeRows]')).toHaveValue('0, 0\n0.5, 1\n1, 0.25');

  // Switch tab inside floating drawer to Assign to condition.
  await page.locator('#editor-tabs').getByRole('button', { name: 'Assign…', exact: true }).click();
  await fields.locator('[name=step]').selectOption('Load');
  await fields.locator('[name=targetKind]').selectOption('Support');
  await fields.locator('[name=amplitudeName]').selectOption('Browser-ramp');
  await page.locator('#apply-edit').click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 3');

  // Assign amplitude to NodalForce via Amplitudes "+" menu.
  await clickCollectionAdd(page, 'model/amplitudes');
  await page.locator('#tree-context-menu').getByRole('menuitem', { name: 'Assign amplitude to condition', exact: true }).click();
  await fields.locator('[name=targetKind]').selectOption('NodalForce');
  await fields.locator('[name=amplitudeName]').selectOption('Browser-ramp');
  await page.locator('#apply-edit').click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 4');

  // Edit amplitude curve from tree.
  await clickItemAction(page, 'Browser-ramp', 'amplitude-save');
  await expect(fields.locator('[name=amplitudeRows]')).toBeVisible();
  await fields.locator('[name=timeSpan]').selectOption('TotalTime');
  await fields.locator('[name=shiftX]').fill('0');
  await fields.locator('[name=shiftY]').fill('0');
  await fields.locator('[name=amplitudeRows]').fill('0,0\n.5,.5\n1,1\n2,.25\n3,.5');
  await page.locator('#apply-edit').click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 5');

  await clickItemAction(page, 'Browser-ramp', 'amplitude-rename');
  await expect(fields.locator('[name=name]')).toHaveValue('Browser-ramp');
  await fields.locator('[name=newName]').fill('Edited-ramp');
  await page.locator('#apply-edit').click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 6');
  let state = await (await page.request.get('/api/workspace')).json();
  expect(state.amplitudeTargets.filter((target: { step: string; amplitude: string }) => target.step === 'Load' && target.amplitude === 'Edited-ramp')).toHaveLength(2);
  expect(state.amplitudes.find((curve: { name: string }) => curve.name === 'Edited-ramp').dependents).toHaveLength(2);
  expect(state.amplitudes.find((curve: { name: string }) => curve.name === 'Edited-ramp').points).toBe(5);

  await clickItemAction(page, 'Edited-ramp', 'amplitude-remove');
  await expect(page.locator('#apply-edit')).toBeDisabled();
  await expect(fields).toContainText('In use by:');

  await clickCollectionAdd(page, 'model/amplitudes');
  await page.locator('#tree-context-menu').getByRole('menuitem', { name: 'Create tabular amplitude', exact: true }).click();
  await fields.locator('[name=name]').fill('Unused');
  await page.locator('#apply-edit').click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 7');

  await clickItemAction(page, 'Unused', 'amplitude-remove');
  await page.locator('#apply-edit').click();
  await expect(page.locator('#web-status')).toContainText('Saved model revision 8');
  expect(sceneRequests).toEqual([]);
  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 9');
  state = await (await page.request.get('/api/workspace')).json();
  expect(state.amplitudes.some((curve: { name: string }) => curve.name === 'Unused')).toBe(true);
  await page.locator('#redo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 10');

  await clickItemAction(page, 'Edited-ramp', 'amplitude-save');
  await expect(fields.locator('[name=amplitudeRows]')).toBeVisible();
  await fields.locator('[name=amplitudeRows]').fill('0,0\n0,1');
  await expect(page.locator('#apply-edit')).toBeDisabled();
  await expect(fields).toContainText('strictly increasing');
  await fields.locator('[name=amplitudeRows]').fill('0,0\n1,1');
  await expect(page.locator('#apply-edit')).toBeEnabled();
  await page.locator('#editor-close').click();

  // A delayed amplitude table fetch cannot overwrite another editor opened after it.
  let release!: () => void;
  const held = new Promise<void>(resolve => { release = resolve; });
  let started!: () => void;
  const seen = new Promise<void>(resolve => { started = resolve; });
  await page.route('**/api/workspace/amplitude?name=Edited-ramp', async route => { started(); await held; await route.continue().catch(() => {}); });
  await clickItemAction(page, 'Edited-ramp', 'amplitude-save');
  await seen;
  await expandBranch(page, 'model/steps/Load');
  await expandBranch(page, 'model/steps/Load/loads');
  const firstLoad = await page.locator('#model-tree details[data-key="model/steps/Load/loads"] .tree-item-btn').first().textContent();
  await clickItemAction(page, firstLoad!, 'force-save');
  release();
  await expect(fields.locator('[name=f1]')).toBeVisible();
  await expect(fields.locator('[name=amplitudeRows]')).toHaveCount(0);
  await expect(page.locator('#web-error')).toBeHidden();
});

test('edit static steps, duplicate independently and replace target conditions', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  const deck = await readFile(fileURLToPath(new URL('../../../../tests/parity/fixtures/support-edit.inp', import.meta.url)));
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  await page.locator('#import-file').setInputFiles({ name: 'steps.inp', mimeType: 'application/octet-stream', buffer: deck });
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Supported model data imported');
  const scenes: string[] = [];
  page.on('request', request => { if (request.url().endsWith('/api/workspace/scene')) scenes.push(request.url()); });
  const fields = page.locator('#editor-fields');
  const save = async (revision: number) => { await page.locator('#apply-edit').click(); await expect(page.locator('#web-status')).toContainText(`Saved model revision ${revision}`); };
  const state = async () => (await page.request.get('/api/workspace')).json();

  await clickStepAction(page, 'Pull', 'step-save');
  await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'step-save');
  await fields.locator('[name=name]').fill('Base');
  await fields.locator('[name=timePeriod]').fill('2');
  await fields.locator('[name=initialTimeIncrement]').fill('.25');
  await fields.locator('[name=maxTimeIncrement]').fill('.5');
  await fields.locator('[name=maxIncrements]').fill('80');
  await fields.locator('[name=solverType]').selectOption('Spooles');
  await fields.locator('[name=frequencyMode]').selectOption('Custom');
  await fields.locator('[name=outputFrequency]').fill('1');
  await save(2);
  await expect(page.locator('#object-info h2')).toHaveText('Base');

  await clickCollectionAdd(page, 'model/steps');
  await fields.locator('[name=name]').fill('Next');
  await fields.locator('[name=incrementationType]').selectOption('Automatic');
  await fields.locator('[name=initialTimeIncrement]').fill('.5');
  await fields.locator('[name=maxTimeIncrement]').fill('.5');
  await fields.locator('[name=maxIncrements]').fill('60');
  await fields.locator('[name=solverType]').selectOption('Spooles');
  await fields.locator('[name=frequencyMode]').selectOption('Custom');
  await fields.locator('[name=outputFrequency]').fill('1');
  await fields.locator('[name=copyPrevious]').selectOption('Yes');
  await save(3);
  expect((await state()).steps[1]).toMatchObject({ name: 'Next', boundaries: 2, loads: 1, fieldOutputs: 2 });

  // Edit force in Next step via tree.
  await expandBranch(page, 'model/steps/Next');
  await expandBranch(page, 'model/steps/Next/loads');
  await page.locator('#model-tree details[data-key="model/steps/Next/loads"] .tree-item-btn').first().dblclick();
  await fields.locator('[name=f1]').fill('.5');
  await save(4);
  const forces = (await state()).forces;
  expect(forces.find((item: { step: string }) => item.step === 'Base').f1).toBe(.25);
  expect(forces.find((item: { step: string }) => item.step === 'Next').f1).toBe(.5);

  await clickStepAction(page, 'Base', 'step-duplicate');
  await fields.locator('[name=newName]').fill('Base-copy');
  await save(5);

  await clickStepAction(page, 'Base-copy', 'step-active');
  await fields.locator('[name=active]').selectOption('Inactive');
  await save(6);
  expect((await state()).steps[2].active).toBe(false);
  expect(((await (await page.request.get('/api/workspace/download/input')).text()).match(/\*Step,/g) ?? []).length).toBe(2);
  expect(scenes).toEqual([]);
  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 7');
  expect((await state()).steps[2].active).toBe(true);
  await page.locator('#redo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 8');
  scenes.length = 0;

  await clickStepAction(page, 'Base-copy', 'step-active');
  await fields.locator('[name=active]').selectOption('Active');
  await save(9);

  await clickStepAction(page, 'Next', 'step-copy-conditions');
  await fields.locator('[name=targetStep]').selectOption('Base-copy');
  await expect(fields).toContainText('Target settings and output requests stay in place');
  await save(10);
  const copied = await state();
  expect(copied.steps[2]).toMatchObject({ name: 'Base-copy', timePeriod: 2, fieldOutputs: 2, loads: 1 });
  expect(copied.forces.find((item: { step: string }) => item.step === 'Base-copy').f1).toBe(.5);

  await clickStepAction(page, 'Base-copy', 'step-remove');
  await save(11);
  expect((await state()).steps).toHaveLength(2);
  await page.locator('#undo').click();
  await expect(page.locator('#web-status')).toContainText('Restored project revision 12');
  scenes.length = 0;

  await clickStepAction(page, 'Base-copy', 'step-save');
  await fields.locator('[name=incrementationType]').selectOption('Direct');
  await expect(fields.locator('[name=minTimeIncrement]')).toBeDisabled();
  await expect(fields.locator('[name=maxTimeIncrement]')).toBeDisabled();
  await fields.locator('[name=timePeriod]').fill('1');
  await save(13);
  expect((await state()).steps[2]).toMatchObject({ incrementationType: 'Direct', minTimeIncrement: .00001, maxTimeIncrement: .5 });

  await clickCollectionAdd(page, 'model/steps');
  await fields.locator('[name=name]').fill('Empty');
  await save(14);
  expect((await state()).steps[3]).toMatchObject({ name: 'Empty', boundaries: 0, loads: 0, fieldOutputs: 2 });

  await clickStepAction(page, 'Empty', 'step-remove');
  await save(15);
  expect((await state()).steps).toHaveLength(3);
  expect(scenes).toEqual([]);
  await expect(page.locator('#web-error')).toBeHidden();

  await clickStepAction(page, 'Base', 'step-save');
  await fields.locator('[name=nlgeom]').selectOption('Yes');
  await page.locator('#apply-edit').click();
  await expect(page.locator('#web-error')).toContainText('NLGEOM');
  expect((await state()).revision).toBe(15);
});

test('open editors while tree previews are pending and load set membership from a tree click', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');
  const mesh = (await readFile(fixtures + 'cube.inp', 'utf8')).split('*MATERIAL')[0]!;
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  await page.locator('#import-file').setInputFiles({ name: 'editor-mesh.inp', mimeType: 'application/octet-stream', buffer: Buffer.from(mesh) });
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Project opened');
  const state = await (await page.request.get('/api/workspace')).json();
  const part = state.summary.parts[0];
  let unblock!: () => void;
  let previewStarted!: () => void;
  const held = new Promise<void>(resolve => { unblock = resolve; });
  const started = new Promise<void>(resolve => { previewStarted = resolve; });
  let previewDone!: () => void;
  const done = new Promise<void>(resolve => { previewDone = resolve; });
  await page.route('**/api/workspace/selection?*', async route => {
    previewStarted(); await held;
    await route.fulfill({ json: { nodes: [1], faces: [] } }).catch(() => {});
    previewDone();
  });
  await expandBranch(page, 'model/mesh/parts');
  await page.locator('#model-tree').getByRole('button', { name: part, exact: true }).click();
  await started;
  // Tree remains immediately responsive while the region preview is in flight.
  await clickItemAction(page, 'ELASTIC', 'material-save');
  await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'material-save');
  unblock(); await done;
  await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'material-save');
  await expandBranch(page, 'model/mesh/node-sets');
  await clickItemAction(page, 'LEFT', 'nodeset-save');
  await expect(page.locator('#editor-drawer')).toHaveAttribute('data-action', 'nodeset-save');
  await expect(page.locator('#selection-count')).toHaveText('4 nodes selected');
  await expect(page.locator('#web-error')).toBeHidden();
});
