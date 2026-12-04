#!/usr/bin/env node
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { createReadStream } from 'node:fs';
import { mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { basename, join } from 'node:path';
import { launchViewer, waitForScene } from './linux-viewer.mjs';

const args = process.argv.slice(2);
const hardware = args.at(-1) === '--hardware';
if (hardware) args.pop();
if (args.length !== 5) {
  console.error('Usage: node scripts/benchmark-prepared-surface.mjs DOTNET PROJECT.pma SERVER.dll CLIENT_DIST OUTPUT.json [--hardware]');
  process.exit(2);
}

const [dotnet, project, server, clientRoot, output] = args;
const sha256 = await checksum(project);
const scratch = await mkdtemp(join(tmpdir(), 'mustelem-surface-bench-'));
const results = [];
try {
  for (let index = 0; index < 3; index++) {
    const cacheHome = join(scratch, String(index));
    const ordinary = await measure(cacheHome, false);
    const prepared = await measure(cacheHome, true);
    assert.deepEqual(prepared.resources, ordinary.resources, 'Prepared geometry differs from the source mesh.');
    for (const name of ['Actors', 'Points', 'Triangles']) assert.equal(prepared.Scene[name], ordinary.Scene[name]);
    results.push({ Unprepared: ordinary, Prepared: prepared });
  }
  assert.equal(await checksum(project), sha256, 'The project changed during the benchmark.');
  const report = {
    Project: { FileName: basename(project), Sha256: sha256 },
    Hardware: hardware,
    Samples: results,
    MedianUnpreparedFirstFrameMilliseconds: median(results.map(result => result.Unprepared.FirstFrameMilliseconds)),
    MedianPreparedFirstFrameMilliseconds: median(results.map(result => result.Prepared.FirstFrameMilliseconds)),
    MedianUnpreparedOrbitFps: median(results.map(result => result.Unprepared.OrbitFps)),
    MedianPreparedOrbitFps: median(results.map(result => result.Prepared.OrbitFps)),
  };
  await writeFile(output, JSON.stringify(report, null, 2) + '\n', { flag: 'wx' });
  console.log('First frame: %s ms unprepared, %s ms prepared. Prepared orbit: %s FPS.',
    report.MedianUnpreparedFirstFrameMilliseconds.toFixed(1), report.MedianPreparedFirstFrameMilliseconds.toFixed(1),
    report.MedianPreparedOrbitFps.toFixed(1));
} finally { await rm(scratch, { recursive: true, force: true }); }

async function measure(cacheHome, expectPrepared) {
  const start = performance.now();
  const viewer = await launchViewer({ dotnet, project, server, clientRoot, headless: !hardware, software: !hardware,
    benchmark: true, cacheHome, viewport: { width: 1920, height: 1080 }, startupTimeoutMs: 120_000 });
  try {
    await waitForScene(viewer, viewer.scene.SceneId);
    const firstFrame = performance.now() - start;
    assert.equal(viewer.publication.UsedPreparedSurface, expectPrepared);
    const { resources } = await viewer.page.evaluate(async sceneId => {
      const response = await fetch(`/api/v1/scenes/${sceneId}/manifest`);
      if (!response.ok) throw new Error(`Unable to read the scene manifest (${response.status}).`);
      return await response.json();
    }, viewer.scene.SceneId);
    await viewer.page.bringToFront();
    const samples = await viewer.page.evaluate(async () => await window.__mustelemBenchmark.measureOrbit(60));
    assert.equal(samples.length, 60);
    const { renderer } = JSON.parse(await viewer.page.locator('#diagnostics').textContent());
    assert(renderer.webgl2Available);
    if (hardware) assert(renderer.webglRenderer && !/swiftshader|software|llvmpipe|softpipe/i.test(renderer.webglRenderer),
      `Chromium reports software rendering: ${renderer.webglRenderer}`);
    const geometry = resources.filter(resource => resource.semantic !== 'pointScalars');
    const semantics = new Set(geometry.map(resource => resource.semantic));
    for (const semantic of ['positions', 'triangleConnectivity', 'sourcePointIds', 'sourceElementIds'])
      assert(semantics.has(semantic), `Missing geometry resource type ${semantic}.`);
    const fingerprints = geometry.map(resource => {
      assert.match(resource.sha256, /^[a-f0-9]{64}$/i);
      return `${resource.semantic}/${resource.byteLength}/${resource.sha256}`;
    }).sort();
    return { Scene: viewer.scene, FirstFrameMilliseconds: firstFrame, Publication: viewer.publication,
      Browser: await viewer.browser.version(), Viewport: viewer.page.viewportSize(), WebGlRenderer: renderer.webglRenderer,
      OrbitFps: 1000 / median(samples), OrbitFrameMilliseconds: samples, resources: fingerprints };
  } finally { await viewer.close(); }
}

function median(values) {
  const sorted = [...values].sort((a, b) => a - b);
  const middle = Math.floor(sorted.length / 2);
  return sorted.length % 2 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
}

async function checksum(path) {
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(path)) hash.update(chunk);
  return hash.digest('hex');
}
