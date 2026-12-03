import { mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';
const { defineConfig } = playwrightTest;
const hardware = process.env.PREPOMAX_BRAKE_HARDWARE === '1';
const linuxGpu = process.env.PREPOMAX_LINUX_PHYSICAL_GPU === '1';
const runRoot = mkdtempSync(join(tmpdir(), 'prepomax-pw-web-'));
export default defineConfig({
  testDir: '.', testMatch: '*.spec.mts', timeout: 60_000, workers: 1, reporter: 'list',
  outputDir: 'test-results/web-workspace',
  use: { baseURL: 'http://localhost:5191', viewport: { width: 1440, height: 960 }, headless: !hardware,
    launchOptions: { args: hardware ? [] : linuxGpu ? ['--use-gl=angle', '--use-angle=gl', '--enable-webgl', '--ignore-gpu-blocklist', '--enable-precise-memory-info'] : ['--use-angle=swiftshader', '--enable-webgl'] } },
  // Each pilot host admits eight workspaces. Keep each test context isolated
  // while running the authoring lifecycles on their own disposable host.
  projects: [
    { name: 'workflows', grepInvert: /edit supports through the tree|author amplitudes|edit static steps/ },
    { name: 'authoring', grep: /edit supports through the tree|author amplitudes|edit static steps/, use: { baseURL: 'http://localhost:5192' } },
  ],
  webServer: [5191, 5192].map(port => ({
    command: 'bash scripts/start-web-workspace.sh',
    cwd: fileURLToPath(new URL('../../../../', import.meta.url)),
    url: `http://localhost:${port}/workspace.html`, timeout: 30_000, reuseExistingServer: false,
    env: { ...process.env, PREPOMAX_WEB_PORT: String(port), PREPOMAX_WEB_WORK_ROOT: join(runRoot, `port-${port}`), PREPOMAX_WEB_MAX_WORKSPACES: '16' },
  })),
});
