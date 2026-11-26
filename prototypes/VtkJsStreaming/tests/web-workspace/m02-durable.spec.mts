import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';

const { test, expect } = playwrightTest;
const fixtures = fileURLToPath(new URL('../../../../portable/tests/fixtures/calculix/', import.meta.url));

test('M02 durable account, multi-project switch, persisted tree selection and cross-owner isolation', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));

  await page.goto('/');
  await expect(page.locator('#web-status')).toContainText('Workspace ready');

  // Register Owner Alice through the real Account dialog.
  await page.locator('#account-button').click();
  await expect(page.locator('#auth-dialog')).toBeVisible();
  const aliceUser = `alice_${Date.now().toString(36)}`;
  await page.locator('#auth-username').fill(aliceUser);
  await page.locator('#auth-password').fill('AliceBrowser#2026');
  await page.locator('#auth-register').click();
  await expect(page.locator('#account-button')).toHaveText(aliceUser);
  await expect(page.locator('#web-status')).toContainText(`Signed in as ${aliceUser}`);

  // Import cube mesh into Alice's first project and select a material in the tree.
  await page.getByRole('button', { name: 'Open / import', exact: true }).click();
  const cube = (await readFile(fixtures + 'cube.inp', 'utf8')).split('*MATERIAL')[0]!;
  await page.locator('#import-file').setInputFiles({ name: 'cube-mesh.inp', mimeType: 'application/octet-stream', buffer: Buffer.from(cube) });
  await page.locator('#import-e').fill('1000');
  await page.locator('#import-nu').fill('0');
  await page.getByRole('button', { name: 'Open in workspace', exact: true }).click();
  await expect(page.locator('#web-status')).toContainText('Project opened');

  const selReply = page.waitForResponse(response => response.url().endsWith('/api/workspace/selection-state') && response.ok());
  await page.locator('#model-tree').getByRole('button', { name: 'ELASTIC', exact: true }).click();
  await selReply;
  await expect(page.locator('#object-actions button[data-action="material-save"]')).toBeVisible();
  await expect(page.locator('#editor-drawer')).toBeHidden();

  // Reload browser page: durable session restores Alice, project revision, 3D scene and selected tree object.
  await page.reload();
  await expect(page.locator('#account-button')).toHaveText(aliceUser);
  await expect(page.locator('#revision')).toContainText('Revision 1');
  await expect(page.locator('#model-tree').getByRole('button', { name: 'ELASTIC', exact: true })).toHaveClass(/selected/);
  await expect(page.locator('#object-info')).toContainText('ELASTIC');
  await expect(page.locator('#object-actions button[data-action="material-save"]')).toBeVisible();

  // Open Projects dialog: check managed artifact entry and create a second owned project.
  await page.locator('#projects-button').click();
  await expect(page.locator('#projects-dialog')).toBeVisible();
  await page.locator('#project-artifacts-box summary').click();
  await expect(page.locator('#artifact-list')).toContainText('cube-mesh.inp');
  await page.locator('#new-project-name').fill('Second Analysis');
  await page.getByRole('button', { name: 'New project', exact: true }).click();
  await expect(page.locator('#project-name')).toHaveText('Second Analysis');
  await expect(page.locator('#revision')).toHaveText('No project');

  // Switch back to Alice's first project via Projects dialog.
  await page.locator('#projects-button').click();
  await page.locator('#project-list .project-item').filter({ hasText: 'Untitled project' }).getByRole('button', { name: 'Open', exact: true }).click();
  await expect(page.locator('#revision')).toContainText('Revision 1');
  await expect(page.locator('#scene-counts')).toContainText('8 points');

  // Sign out and register Owner Bob; Bob must see an empty workspace and none of Alice's projects.
  await page.locator('#account-button').click();
  await page.locator('#auth-logout').click();
  await expect(page.locator('#web-status')).toHaveText('Signed out.');
  await expect(page.locator('#auth-dialog')).toBeVisible();
  const bobUser = `bob_${Date.now().toString(36)}`;
  await page.locator('#auth-username').fill(bobUser);
  await page.locator('#auth-password').fill('BobBrowser#2026');
  await page.locator('#auth-register').click();
  await expect(page.locator('#account-button')).toHaveText(bobUser);
  await expect(page.locator('#revision')).toHaveText('No project');
  await page.locator('#projects-button').click();
  await expect(page.locator('#project-list')).not.toContainText('Second Analysis');
  await page.locator('#projects-close').click();

  // Verify narrow mobile viewport has no horizontal overflow and zero page errors.
  await page.setViewportSize({ width: 390, height: 844 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await expect(page.locator('#web-error')).toBeHidden();
  expect(errors).toEqual([]);
});
