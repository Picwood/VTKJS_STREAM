import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { expect, test } = playwrightTest;

const SHOT_DIR = (process.env.MUSTELEM_M09_SHOT_DIR ?? process.env.PREPOMAX_M09_SHOT_DIR) ?? '';

const BAR_INP = `*Heading
M09 Browser Bar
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
*Elset, Elset=LEFT_HALF
1, 2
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

function buildComplexBarFrd(): string {
  const coords: Array<[number, number, number, number]> = [
    [1, 0, 0, 0], [2, 0, 1, 0], [3, 0, 0, 1], [4, 0, 1, 1],
    [5, 1, 0, 0], [6, 1, 1, 0], [7, 1, 0, 1], [8, 1, 1, 1],
    [9, 2, 0, 0], [10, 2, 1, 0], [11, 2, 0, 1], [12, 2, 1, 1],
    [13, 3, 0, 0], [14, 3, 1, 0], [15, 3, 0, 1], [16, 3, 1, 1],
    [17, 4, 0, 0], [18, 4, 1, 0], [19, 4, 0, 1], [20, 4, 1, 1],
  ];
  const elems: Array<[number, number[]]> = [
    [1, [1, 5, 6, 2, 3, 7, 8, 4]],
    [2, [5, 9, 10, 6, 7, 11, 12, 8]],
    [3, [9, 13, 14, 10, 11, 15, 16, 12]],
    [4, [13, 17, 18, 14, 15, 19, 20, 16]],
  ];
  const fmtExp = (v: number): string => {
    const abs = Math.abs(v);
    const exp = abs === 0 ? 0 : Math.floor(Math.log10(abs));
    const mant = abs === 0 ? 0 : abs / Math.pow(10, exp);
    const sign = v < 0 ? '-' : ' ';
    const expSign = exp < 0 ? '-' : '+';
    return `${sign}${mant.toFixed(5)}E${expSign}${String(Math.abs(exp)).padStart(2, '0')}`;
  };
  const pad = (n: number, w: number) => String(n).padStart(w, ' ');
  const lines: string[] = [
    '    1C',
    '    1UDATE              01.dec.2026',
    '    1UTIME              12:00:00',
    `    2C${pad(coords.length, 30)}                                     1`,
  ];
  for (const [id, x, y, z] of coords) {
    lines.push(` -1${pad(id, 10)}${fmtExp(x)}${fmtExp(y)}${fmtExp(z)}`);
  }
  lines.push(' -3');
  lines.push(`    3C${pad(elems.length, 30)}                                     1`);
  for (const [eid, conn] of elems) {
    lines.push(` -1${pad(eid, 10)}    1    0    1`);
    lines.push(' -2' + conn.map(n => pad(n, 10)).join(''));
  }
  lines.push(' -3');
  const blocks: Array<[number, string, number]> = [
    [1, 'DISP', 3.0],
    [2, 'DISPI', 4.0],
  ];
  for (const [idx, fname, coeff] of blocks) {
    lines.push(`    1PSTEP${pad(idx, 24)}${pad(0, 12)}${pad(1, 12)}`);
    lines.push(`  100CL  101${fmtExp(50.0)}${pad(coords.length, 12)}                     1    1           1`);
    lines.push(` -4  ${fname.padEnd(10, ' ')}  4    1`);
    lines.push(' -5  D1          1    2    1    0');
    lines.push(' -5  D2          1    2    2    0');
    lines.push(' -5  D3          1    2    3    0');
    lines.push(' -5  ALL         1    2    0    0    1ALL');
    for (const [id, x] of coords) {
      lines.push(` -1${pad(id, 10)}${fmtExp(coeff * x)}${fmtExp(0)}${fmtExp(0)}`);
    }
    lines.push(' -3');
  }
  lines.push(' 9999');
  return lines.join('\n') + '\n';
}

async function openCard(page: import('@playwright/test').Page, cardId: string): Promise<void> {
  const details = page.locator(`#${cardId}`);
  if ((await details.getAttribute('open')) === null) {
    await details.locator(':scope > summary').click();
  }
}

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

async function selectFieldMatching(page: import('@playwright/test').Page, pattern: RegExp): Promise<void> {
  await expect(page.locator('#show-field')).toBeEnabled({ timeout: 20_000 });
  const value = await page.locator('#result-field').evaluate((el, rawPattern) => {
    const sel = el as HTMLSelectElement;
    const re = new RegExp(rawPattern.source, rawPattern.flags);
    const opt = Array.from(sel.options).find(o => re.test(o.textContent ?? ''));
    return opt?.value ?? '';
  }, { source: pattern.source, flags: pattern.flags });
  expect(value, `Expected a field option matching ${pattern}`).not.toBe('');
  const current = await page.locator('#result-field').inputValue();
  if (current !== value) {
    await page.locator('#result-field').selectOption(value);
    await Promise.all([
      page.waitForResponse(resp => resp.url().includes(`/api/workspace/results/summary?field=${value}`) && resp.ok(), { timeout: 25_000 }),
      page.locator('#show-field').click(),
    ]);
  }
  await expect(page.locator('#field-stats')).toContainText('Maximum', { timeout: 20_000 });
  await expect(page.locator('#probe-node-id')).not.toHaveValue('', { timeout: 15_000 });
}

async function probeNodeValue(page: import('@playwright/test').Page, nodeId: number): Promise<number> {
  await expect(page.locator('#field-probe-card')).toBeVisible({ timeout: 20_000 });
  await expect(page.locator('#probe-node-btn')).toBeEnabled({ timeout: 15_000 });
  await page.locator('#probe-node-id').fill(String(nodeId));
  await expect(page.locator('#probe-node-id')).toHaveValue(String(nodeId));
  await page.locator('#probe-node-btn').click();
  await expect(page.locator('#probe-result')).toContainText(`Node ${nodeId}:`, { timeout: 15_000 });
  const text = await page.locator('#probe-result').innerText();
  const match = text.match(new RegExp(`Node\\s+${nodeId}:\\s*([0-9.eE+-]+)`));
  expect(match, `Could not parse numeric value from "${text}"`).not.toBeNull();
  return Number(match![1]);
}

test.describe('M09 advanced post-processing browser WebGL2 workflow', () => {
  test('multi-result sets, complex results, derived fields, derived histories + XY + journal replay, Viridis/legend/section/explode/symmetry/animation/annotations, PNG capture, and WebGL context recovery', async ({ page }) => {
    test.setTimeout(180_000);
    await page.setViewportSize({ width: 1440, height: 960 });

    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'm09-pw-'));
    const inpPath = path.join(tmpDir, 'm09-bar.inp');
    const complexFrdPath = path.join(tmpDir, 'harmonic_50hz.frd');
    fs.writeFileSync(inpPath, BAR_INP, 'utf8');
    fs.writeFileSync(complexFrdPath, buildComplexBarFrd(), 'utf8');

    try {
      await page.goto('/workspace.html');
      await expect(page.locator('#open-project')).toBeVisible();

      // 1. Import 4-element bar INP
      await page.locator('#open-project').click();
      await page.locator('#import-file').setInputFiles(inpPath);
      await page.locator('#import-form button[type="submit"]').click();
      await expect(page.locator('#project-summary')).toContainText('20 nodes', { timeout: 30_000 });
      await expect(page.locator('#run-analysis-btn')).toBeEnabled();

      // 2. Run Hosted CalculiX Load Case 1 (100 N) and open results -> Result Set 1
      await page.locator('#run-analysis-btn').click();
      await expect(page.locator('#editor-drawer')).toBeVisible();
      await page.locator('#edit-form input[name="jobName"]').fill('LoadCase_100N');
      await page.locator('#start-hosted-solve').click();
      await expect(page.locator('.solver-job-item', { hasText: 'LoadCase_100N' }).locator('.job-pill')).toContainText('Succeeded', { timeout: 60_000 });
      await expect(page.locator('#open-job-results')).toBeVisible({ timeout: 15_000 });
      await page.locator('#open-job-results').click();
      await expect(page.locator('#web-status')).toContainText('Solver results attached and displayed in 3D.', { timeout: 30_000 });
      await expect(page.locator('#results-panel')).toBeVisible();
      await expect(page.locator('#m09-result-sets-list')).toContainText('LoadCase_100N');

      // Record LoadCase_100N DISP.U1 probe at node 20
      await selectFieldMatching(page, /DISP\s*·\s*U1/i);
      const u1Case1 = await probeNodeValue(page, 20);
      expect(u1Case1).toBeGreaterThan(0.005);

      // 3. Edit load to 300 N and run Load Case 2 -> Result Set 2
      await page.locator('#prepare-tab').click();
      await expandBranch(page, 'model/steps');
      const firstStepKey = await page.locator('#model-tree details[data-key^="model/steps/"]').first().getAttribute('data-key');
      expect(firstStepKey).toBeTruthy();
      await expandBranch(page, firstStepKey!);
      await expandBranch(page, `${firstStepKey!}/loads`);
      await page.locator(`#model-tree details[data-key="${firstStepKey!}/loads"] .tree-item-btn`).first().click();
      await page.locator('#object-actions button', { hasText: 'Edit' }).first().click();
      await expect(page.locator('#editor-drawer')).toBeVisible();
      await page.locator('#edit-form input[name="f1"]').fill('300');
      await page.locator('#apply-edit').click();
      await expect(page.locator('#editor-drawer')).toBeHidden({ timeout: 15_000 });

      await page.locator('#run-analysis-btn').click();
      await expect(page.locator('#editor-drawer')).toBeVisible();
      await page.locator('#edit-form input[name="jobName"]').fill('LoadCase_300N');
      await page.locator('#start-hosted-solve').click();
      await expect(page.locator('.solver-job-item', { hasText: 'LoadCase_300N' }).locator('.job-pill')).toContainText('Succeeded', { timeout: 60_000 });
      await page.locator('#open-job-results').click();
      await expect(page.locator('#web-status')).toContainText('Solver results attached and displayed in 3D.', { timeout: 30_000 });
      await expect(page.locator('#results-panel')).toBeVisible();
      await expect(page.locator('#m09-result-sets-list')).toContainText('LoadCase_100N');
      await expect(page.locator('#m09-result-sets-list')).toContainText('LoadCase_300N');

      // Verify switching active result set does NOT mutate model revision
      const revBeforeSwitch = await page.locator('#revision').innerText();
      await page.locator('#m09-result-sets-list .m09-item', { hasText: 'LoadCase_100N' }).locator('button', { hasText: 'Activate' }).click();
      await expect(page.locator('#m09-result-sets-list .m09-item.active')).toContainText('LoadCase_100N', { timeout: 20_000 });
      expect(await page.locator('#revision').innerText()).toBe(revBeforeSwitch);

      // Switch back to LoadCase_300N
      await page.locator('#m09-result-sets-list .m09-item', { hasText: 'LoadCase_300N' }).locator('button', { hasText: 'Activate' }).click();
      await expect(page.locator('#m09-result-sets-list .m09-item.active')).toContainText('LoadCase_300N', { timeout: 20_000 });
      await selectFieldMatching(page, /DISP\s*·\s*U1/i);
      const u1Case2 = await probeNodeValue(page, 20);
      expect(u1Case2 / u1Case1).toBeCloseTo(3.0, 3);

      // 4. Upload Complex Harmonic FRD as 3rd result set and verify Magnitude & RealAtAngle(90°)
      await page.locator('#m09-add-result-set-file').setInputFiles(complexFrdPath);
      await expect(page.locator('#m09-complex-bar')).toBeVisible({ timeout: 25_000 });
      await page.locator('#m09-complex-type').selectOption('Magnitude');
      await page.locator('#m09-complex-apply').click();
      await expect(page.locator('#web-status')).toContainText('Complex component set to Magnitude', { timeout: 15_000 });
      await selectFieldMatching(page, /DISP\s*·\s*U1/i);
      const magVal = await probeNodeValue(page, 17);
      expect(magVal).toBeCloseTo(20.0, 2);

      await page.locator('#m09-complex-type').selectOption('RealAtAngle');
      await page.locator('#m09-complex-angle').fill('90');
      await page.locator('#m09-complex-apply').click();
      await expect(page.locator('#web-status')).toContainText('Complex component set to RealAtAngle', { timeout: 15_000 });
      await selectFieldMatching(page, /DISP\s*·\s*U1/i);
      const ang90Val = await probeNodeValue(page, 17);
      expect(ang90Val).toBeCloseTo(-16.0, 1);

      // Reset complex mode to Real and switch back to LoadCase_300N
      await page.locator('#m09-complex-type').selectOption('Real');
      await page.locator('#m09-complex-angle').fill('0');
      await page.locator('#m09-complex-apply').click();
      await expect(page.locator('#web-status')).toContainText('Complex component set to Real', { timeout: 15_000 });
      await page.locator('#m09-result-sets-list .m09-item', { hasText: 'LoadCase_300N' }).locator('button', { hasText: 'Activate' }).click();
      await expect(page.locator('#web-status')).toContainText('Switched active result set to "LoadCase_300N"', { timeout: 20_000 });

      // 5. M09-T01: Derived Fields (Equation + Limit ElementSets + Envelope)
      await openCard(page, 'm09-derived-fields-card');
      await page.locator('#m09-df-name').fill('NormMises');
      await page.locator('#m09-df-kind').selectOption('equation');
      await page.locator('#m09-df-equation').fill('=STRESS.MISES / 235.0');
      await page.locator('#m09-df-unit').fill('/');
      await page.locator('#m09-df-submit').click();
      await expect(page.locator('#web-status')).toContainText('Created derived field "NormMises"', { timeout: 25_000 });
      await expect(page.locator('#m09-derived-fields-list')).toContainText('NormMises');

      await page.locator('#m09-df-name').fill('HalfLimit');
      await page.locator('#m09-df-kind').selectOption('limit');
      await page.locator('#m09-df-field').fill('STRESS');
      await page.locator('#m09-df-comp').fill('MISES');
      await page.locator('#m09-df-based-on').selectOption('ElementSets');
      await page.locator('#m09-df-limits').fill('LEFT_HALF = 500');
      await page.locator('#m09-df-submit').click();
      await expect(page.locator('#web-status')).toContainText('Created derived field "HalfLimit"', { timeout: 25_000 });
      await expect(page.locator('#m09-derived-fields-list')).toContainText('HalfLimit');

      // Display derived field NormMises in 3D!
      await selectFieldMatching(page, /NormMises\s*·\s*VALUE/i);
      await expect(page.locator('#field-summary')).toContainText('5.1183 /', { timeout: 20_000 });

      // 6. M09-T02: Derived Histories + XY Plot + Command Journal Replay
      await openCard(page, 'm09-derived-histories-card');
      await page.locator('#m09-dh-name').fill('TipU1');
      await page.locator('#m09-dh-kind').selectOption('from_field');
      await page.locator('#m09-dh-field').fill('DISP');
      await page.locator('#m09-dh-comp').fill('U1');
      await page.locator('#m09-dh-reg-type').selectOption('NodeSetName');
      await page.locator('#m09-dh-reg-name').fill('RIGHT');
      await page.locator('#m09-dh-filter1').selectOption('Average');
      await page.locator('#m09-dh-filter1-opt').selectOption('Rows');
      await page.locator('#m09-dh-submit').click();
      await expect(page.locator('#web-status')).toContainText('Created derived history "TipU1"', { timeout: 20_000 });

      await page.locator('#m09-dh-name').fill('LoadCurve');
      await page.locator('#m09-dh-kind').selectOption('from_table');
      await page.locator('#m09-dh-table').fill('0, 0\n1, 300');
      await page.locator('#m09-dh-xunit').fill('s');
      await page.locator('#m09-dh-yunit').fill('N');
      await page.locator('#m09-dh-submit').click();
      await expect(page.locator('#web-status')).toContainText('Created derived history "LoadCurve"', { timeout: 20_000 });

      await page.locator('#m09-dh-name').fill('BarVol');
      await page.locator('#m09-dh-kind').selectOption('from_integration');
      await page.locator('#m09-dh-int-type').selectOption('Volume');
      await page.locator('#m09-dh-int-result').selectOption('Geometry');
      await page.locator('#m09-dh-reg-type').selectOption('ElementSetName');
      await page.locator('#m09-dh-reg-name').fill('SOLID');
      await page.locator('#m09-dh-submit').click();
      await expect(page.locator('#web-status')).toContainText('Created derived history "BarVol"', { timeout: 20_000 });

      await page.locator('#m09-dh-name').fill('ForceVsDisp');
      await page.locator('#m09-dh-kind').selectOption('xy');
      await page.locator('#m09-dh-src1').fill('TipU1.DISP.U1');
      await page.locator('#m09-dh-src2').fill('LoadCurve.TABLE.VALUE');
      await page.locator('#m09-dh-submit').click();
      await expect(page.locator('#web-status')).toContainText('Created derived history "ForceVsDisp"', { timeout: 20_000 });
      await expect(page.locator('#m09-journal-count')).toContainText('4 recorded commands');

      // Open ForceVsDisp XY chart in drawer and verify SVG polyline + X-axis label
      await page.locator('#m09-derived-histories-list .m09-item', { hasText: 'ForceVsDisp' }).locator('button', { hasText: 'Plot' }).click();
      await expect(page.locator('#history-drawer')).toBeVisible({ timeout: 15_000 });
      await expect(page.locator('#history-chart svg')).toBeVisible();
      await expect(page.locator('#history-table-wrap')).toContainText('300');
      await maybeShot(page, '02-xy-history-chart.png');
      await page.locator('#history-close').click();
      await expect(page.locator('#history-drawer')).toBeHidden();

      // Replay history command journal
      await page.locator('#m09-journal-replay').click();
      await expect(page.locator('#web-status')).toContainText('Replayed 4 history command(s); 4 active.', { timeout: 20_000 });

      // 7. M09-T03: Viridis Color Map + Display-Only Legend Clamp + Undeformed Overlay + 3D Annotations
      await selectFieldMatching(page, /DISP\s*·\s*U1/i);
      await page.locator('#deformation').fill('25');
      await Promise.all([
        page.waitForResponse(resp => resp.url().includes('/api/workspace/results/summary') && resp.ok(), { timeout: 25_000 }),
        page.locator('#show-field').click(),
      ]);
      await expect(page.locator('#web-status')).toContainText('Result field displayed.', { timeout: 20_000 });

      await openCard(page, 'm09-presentation-card');
      await page.locator('#m09-color-map').selectOption('Viridis');
      await page.locator('#m09-legend-auto').uncheck();
      await page.locator('#m09-legend-min').fill('0.001');
      await page.locator('#m09-legend-max').fill('0.005');
      await page.locator('#m09-undeformed-overlay').check();
      await page.locator('#m09-show-minmax').check();
      await page.locator('#m09-apply-view-btn').click();
      await page.waitForTimeout(800);
      const viewErr = await page.locator('#web-error').innerText();
      expect(viewErr, `Unexpected #web-error after #m09-apply-view-btn: "${viewErr}"`).toBe('');
      await expect(page.locator('#web-status')).toContainText('Updated display: ColorContours · Viridis', { timeout: 15_000 });

      // Verify display-only legend clamp NEVER changes physical probe value!
      const clampedProbeVal = await probeNodeValue(page, 20);
      expect(clampedProbeVal).toBeCloseTo(u1Case2, 5);

      // Pin custom 3D node annotation
      await openCard(page, 'm09-annotations-card');
      await page.locator('#m09-ann-node').fill('20');
      await page.locator('#m09-ann-text').fill('Tip Max');
      await page.locator('#m09-ann-add').click();
      await expect(page.locator('#web-status')).toContainText('Pinned 3D callout on node #20', { timeout: 15_000 });
      await expect(page.locator('#m09-annotations-list')).toContainText('Tip Max');
      await expect(page.locator('#web-viewport .annotation-callout')).toHaveCount(3, { timeout: 15_000 });
      await maybeShot(page, '01-viridis-deformed-annotations.png');

      // 8. Section Cut + Symmetry Transformation + Exploded View + Animation
      await openCard(page, 'm09-geometry-views-card');
      await page.locator('#m09-section-apply').click();
      await expect(page.locator('#web-status')).toContainText('Section cut active', { timeout: 15_000 });
      await page.locator('#m09-tf-name').fill('SymY');
      await page.locator('#m09-tf-kind').selectOption('Symmetry');
      await page.locator('#m09-tf-p1').fill('0, 0, 0');
      await page.locator('#m09-tf-p2').fill('0, 1, 0');
      await page.locator('#m09-tf-add').click();
      await expect(page.locator('#web-status')).toContainText('Added Symmetry transformation "SymY"', { timeout: 15_000 });
      await expect(page.locator('#m09-transforms-list')).toContainText('SymY');

      await page.locator('#m09-explode-method').selectOption('CenterPoint');
      await page.locator('#m09-explode-scale').fill('0.5');
      await page.locator('#m09-explode-center').fill('0, 0, 0');
      await page.locator('#m09-explode-apply').click();
      await expect(page.locator('#web-status')).toContainText('Exploded view applied', { timeout: 15_000 });

      const diag = await page.evaluate(() => (window as unknown as { __workspaceDiagnostics: () => Record<string, unknown> }).__workspaceDiagnostics());
      expect(diag.colorMap).toBe('Viridis');
      expect((diag.sectionView as { active: boolean }).active).toBe(true);
      expect((diag.transformations as { matrices: number; actors: number; visibleActors: number }).matrices).toBeGreaterThan(0);
      expect((diag.transformations as { matrices: number; actors: number; visibleActors: number }).visibleActors).toBeGreaterThan(0);
      expect(Object.keys(diag.explodedOffsets as Record<string, unknown>).length).toBeGreaterThan(0);
      await maybeShot(page, '03-section-symmetry-explode.png');

      // Animation scale sweep step
      await openCard(page, 'm09-animation-card');
      await page.locator('#m09-anim-mode').selectOption('scale');
      await page.locator('#m09-anim-next').click();
      await expect(page.locator('#m09-anim-status')).toContainText(' / ', { timeout: 15_000 });
      const animDiag = await page.evaluate(() => ((window as unknown as { __workspaceDiagnostics: () => { animation: { totalSteps: number; currentStep: number } } }).__workspaceDiagnostics()).animation);
      expect(animDiag.totalSteps).toBeGreaterThanOrEqual(5);
      expect(animDiag.currentStep).toBe(1);

      // 9. PNG Viewport Capture (1x opaque vs 2x transparent RGBA)
      const cap1 = await page.evaluate(() => (window as unknown as { __captureViewportPng: (t: boolean, m: number) => Promise<{ width: number; height: number; transparent: boolean; headerHex: string }> }).__captureViewportPng(false, 1));
      const cap2 = await page.evaluate(() => (window as unknown as { __captureViewportPng: (t: boolean, m: number) => Promise<{ width: number; height: number; transparent: boolean; headerHex: string }> }).__captureViewportPng(true, 2));
      expect(cap1.headerHex.startsWith('89504e470d0a1a0a')).toBe(true);
      expect(cap2.headerHex.startsWith('89504e470d0a1a0a')).toBe(true);
      // PNG IHDR color type byte is at offset 25 (hex chars 50..52) -> 06 = Truecolor with Alpha (RGBA)
      expect(cap2.headerHex.slice(50, 52)).toBe('06');
      expect(cap2.width).toBe(cap1.width * 2);
      expect(cap2.height).toBe(cap1.height * 2);

      // 10. WebGL Context-Loss & Restore Recovery (no page reload, scene & overlays preserved)
      const lostDispatched = await page.evaluate(() => {
        const canvas = document.querySelector<HTMLCanvasElement>('#web-viewport canvas');
        if (!canvas) return false;
        const gl = canvas.getContext('webgl2') || canvas.getContext('webgl');
        const ext = gl?.getExtension('WEBGL_lose_context');
        if (ext) {
          ext.loseContext();
          (window as unknown as { __m09LoseExt?: WEBGL_lose_context }).__m09LoseExt = ext;
          return true;
        }
        canvas.dispatchEvent(new Event('webglcontextlost', { cancelable: true }));
        return true;
      });
      expect(lostDispatched).toBe(true);
      await expect(page.locator('#webgl-recovery-banner')).toBeVisible({ timeout: 10_000 });
      const diagLost = await page.evaluate(() => (window as unknown as { __workspaceDiagnostics: () => { contextLost: boolean } }).__workspaceDiagnostics());
      expect(diagLost.contextLost).toBe(true);

      // Restore via recovery button (recreates WebGL2 context and reloads active scene)
      await page.locator('#webgl-recover-btn').click();
      await expect(page.locator('#web-status')).toContainText('3D viewport restored cleanly.', { timeout: 25_000 });
      await expect(page.locator('#webgl-recovery-banner')).toBeHidden();
      const diagRestored = await page.evaluate(() => (window as unknown as { __workspaceDiagnostics: () => { contextLost: boolean; renderer: { rendererActors: number; pipelineChunks: number } | null } }).__workspaceDiagnostics());
      expect(diagRestored.contextLost).toBe(false);
      expect(diagRestored.renderer?.rendererActors ?? 0).toBeGreaterThan(0);
      expect(diagRestored.renderer?.pipelineChunks ?? 0).toBeGreaterThan(0);
      await maybeShot(page, '04-after-webgl-restore.png');
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});
