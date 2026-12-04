import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

const fixtures = fileURLToPath(new URL('../../../../portable/tests/fixtures/calculix/', import.meta.url));

const CUBE_WITH_SURFACES_INP = `*NODE, NSET=ALLNODES
1, 0, 0, 0
2, 1, 0, 0
3, 1, 1, 0
4, 0, 1, 0
5, 0, 0, 1
6, 1, 0, 1
7, 1, 1, 1
8, 0, 1, 1
*ELEMENT, TYPE=C3D8, ELSET=SOLID
1, 1, 2, 3, 4, 5, 6, 7, 8
*NSET, NSET=LEFT
1, 4, 5, 8
*NSET, NSET=RIGHT
2, 3, 6, 7
*ELSET, ELSET=SOLID_S4
1
*ELSET, ELSET=SOLID_S6
1
*SURFACE, NAME=LOADED, TYPE=ELEMENT
SOLID_S4, S4
*SURFACE, NAME=FIXED_SURF, TYPE=ELEMENT
SOLID_S6, S6
`;

const SAMPLE_DAT = `
 displacements (vx,vy,vz) for set RIGHT and time  0.5000000E+00

 2 5.000000E-04 0.000000E+00 0.000000E+00
 3 5.000000E-04 0.000000E+00 0.000000E+00

 displacements (vx,vy,vz) for set RIGHT and time  0.1000000E+01

 2 1.000000E-03 0.000000E+00 0.000000E+00
 3 1.000000E-03 0.000000E+00 0.000000E+00
`;

async function expandBranch(page: import('@playwright/test').Page, key: string): Promise<void> {
  const details = page.locator(`#model-tree details[data-key="${key}"]`);
  if ((await details.getAttribute('open')) === null) {
    await details.locator(':scope > summary').click();
  }
}

test('M05/M06: author density, plasticity, RP, constraint, contact, loads, outputs, then inspect FRD/DAT, probe & standalone FRD', async ({ page }) => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'mustelem-pw-m05-m06-'));
  const inpFile = path.join(tmpDir, 'cube-m05.inp');
  const datFile = path.join(tmpDir, 'cube.dat');
  fs.writeFileSync(inpFile, CUBE_WITH_SURFACES_INP);
  fs.writeFileSync(datFile, SAMPLE_DAT);

  try {
    await page.goto('/workspace.html');
    await expect(page.locator('#empty-open')).toBeVisible();

    // 1. Import mesh with named surfaces.
    await page.locator('#empty-open').click();
    await page.locator('#import-file').setInputFiles(inpFile);
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#model-tree')).toContainText('ELASTIC', { timeout: 15000 });

    // 2. Edit material density + plasticity via Inspector card actions & verify Mustelem symbols on cards.
    await expandBranch(page, 'model/materials');
    await page.locator('#model-tree details[data-key="model/materials"] .tree-item-btn').first().click();
    await expect(page.locator('#object-info .symbol-badge')).toHaveAttribute('data-symbol', 'material');
    await page.locator('#object-actions button[data-action="material-density-save"]').click();
    await expect(page.locator('#editor-drawer')).toBeVisible();
    await expect(page.locator('#editor-symbol')).toHaveAttribute('data-symbol', 'material');
    await page.locator('#edit-form input[name="density"]').fill('7.85e-9');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#editor-drawer')).toBeHidden();

    // Add plasticity curve.
    await page.locator('#object-actions button[data-action="material-plastic-save"]').click();
    await page.locator('#edit-form textarea[name="plasticRows"]').fill('250, 0\n350, 0.05');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#editor-drawer')).toBeHidden();
    await expect(page.locator('#object-info')).toContainText('Plastic');

    // 3. Create Reference Point under Features -> Reference Points -> "+".
    await expandBranch(page, 'model/features');
    await page.locator('#model-tree details[data-key="model/features/reference-points"] > summary .tree-add-btn').click();
    await expect(page.locator('#editor-symbol')).toHaveAttribute('data-symbol', 'reference-point');
    await page.locator('#edit-form input[name="name"]').fill('RP-End');
    await page.locator('#edit-form input[name="x"]').fill('1');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#model-tree')).toContainText('RP-End');

    // 4. Create Rigid Body constraint under Constraints -> "+" menu.
    await page.locator('#model-tree details[data-key="model/constraints"] > summary .tree-add-btn').click();
    await page.locator('#tree-context-menu').getByRole('menuitem', { name: 'Create rigid body', exact: true }).click();
    await expect(page.locator('#editor-symbol')).toHaveAttribute('data-symbol', 'constraint');
    await page.locator('#edit-form input[name="name"]').fill('RB-End');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#model-tree')).toContainText('RB-End');

    // 5. Create Surface Interaction & Contact Pair under Contacts.
    await expandBranch(page, 'model/contacts');
    await page.locator('#model-tree details[data-key="model/contacts/interactions"] > summary .tree-add-btn').click();
    await page.locator('#edit-form input[name="name"]').fill('Law-Main');
    await page.locator('#edit-form input[name="frictionCoefficient"]').fill('0.2');
    await page.locator('#apply-edit').click();
    await page.locator('#model-tree details[data-key="model/contacts/pairs"] > summary .tree-add-btn').click();
    await page.locator('#tree-context-menu').getByRole('menuitem', { name: 'Create contact pair', exact: true }).click();
    await page.locator('#edit-form input[name="name"]').fill('Pair-Main');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#model-tree')).toContainText('Pair-Main');

    // 6. Create Pressure & Gravity loads + Field Output under load-1.
    await expandBranch(page, 'model/steps');
    await expandBranch(page, 'model/steps/load-1');
    await page.locator('#model-tree details[data-key="model/steps/load-1/loads"] > summary .tree-add-btn').click();
    await page.locator('#tree-context-menu').getByRole('menuitem', { name: 'Create uniform pressure', exact: true }).click();
    await page.locator('#edit-form input[name="name"]').fill('Press-Top');
    await page.locator('#edit-form input[name="magnitude"]').fill('-5');
    await page.locator('#apply-edit').click();
    await page.locator('#model-tree details[data-key="model/steps/load-1/loads"] > summary .tree-add-btn').click();
    await page.locator('#tree-context-menu').getByRole('menuitem', { name: 'Create gravity load', exact: true }).click();
    await page.locator('#edit-form input[name="name"]').fill('Grav-Y');
    await page.locator('#apply-edit').click();
    await page.locator('#model-tree details[data-key="model/steps/load-1/field-outputs"] > summary .tree-add-btn').click();
    await page.locator('#edit-form input[name="name"]').fill('Contact-FO');
    await page.locator('#edit-form select[name="outputKind"]').selectOption('Contact');
    await page.locator('#apply-edit').click();
    await expect(page.locator('#model-tree')).toContainText('Contact-FO');

    // 7. M06 Handoff bundle download + provenance SHA-256 display.
    const handoffPromise = page.waitForEvent('download');
    await page.locator('#export-handoff').click();
    const handoffDl = await handoffPromise;
    expect(handoffDl.suggestedFilename()).toMatch(/^analysis-r\d+-handoff\.zip$/);

    // 8. Switch to Results, verify handoff provenance, upload FRD + DAT, probe node & view History Plot/Table/CSV.
    await page.locator('#results-tab').click();
    await expect(page.locator('#result-provenance')).toContainText('Last handoff:');
    await page.locator('#result-file').setInputFiles(path.join(fixtures, 'cube.frd'));
    await expect(page.locator('#field-probe-card')).toBeVisible({ timeout: 15000 });
    await expect(page.locator('#field-stats')).toContainText('Maximum');

    // Probe node 2 at 0x and 10x scale.
    await page.locator('#probe-node-id').fill('2');
    await page.locator('#probe-node-btn').click();
    await expect(page.locator('#probe-result')).toContainText('Node 2:');
    await page.locator('.scale-preset-btn[data-scale="10"]').click();
    await page.locator('#probe-node-btn').click();
    await expect(page.locator('#probe-result')).toContainText('at 10×');

    // Upload DAT history and open floating History Plot & Table Drawer.
    await page.locator('#result-dat-file').setInputFiles(datFile);
    await expect(page.locator('#history-catalog-box')).toBeVisible({ timeout: 10000 });
    await page.locator('#history-series-list button').filter({ hasText: 'U1' }).first().click();
    await expect(page.locator('#history-drawer')).toBeVisible();
    await expect(page.locator('#history-chart svg.history-chart-svg')).toBeVisible();
    await expect(page.locator('#history-table-wrap table.history-table')).toContainText('0.001');

    const csvPromise = page.waitForEvent('download');
    await page.locator('#history-export-btn').click();
    const csvDl = await csvPromise;
    expect(csvDl.suggestedFilename()).toMatch(/\.csv$/);
    await page.locator('#history-close').click();
    await expect(page.locator('#history-drawer')).toBeHidden();

    // 9. Open standalone FRD directly through Open / import dialog.
    await page.locator('#open-project').click();
    await page.locator('#import-file').setInputFiles(path.join(fixtures, 'cube.frd'));
    await page.locator('#import-form button[type="submit"]').click();
    await expect(page.locator('#results-tab')).toHaveClass(/active/, { timeout: 15000 });
    await expect(page.locator('#field-probe-card')).toBeVisible();
    await expect(page.locator('#web-status')).toContainText('Standalone FRD');
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
