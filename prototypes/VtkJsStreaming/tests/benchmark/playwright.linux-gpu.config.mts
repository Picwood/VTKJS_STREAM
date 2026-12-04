import { fileURLToPath } from 'node:url';
import playwrightTest from '../../src/client/node_modules/@playwright/test/index.js';

const { defineConfig } = playwrightTest;
const prototypeRoot = fileURLToPath(new URL('../../', import.meta.url));
const clientRoot = fileURLToPath(new URL('../../src/client/', import.meta.url));
// Honest hardware-acceleration config for native Linux physical GPU (Intel RPL-S Mesa Vulkan/EGL)
// using bundled Playwright Chromium (system Google Chrome is not required).
// Set MUSTELEM_BENCHMARK_HEADLESS=1 explicitly when no interactive X11/Wayland desktop window is attached
// so large-benchmark.spec.ts honestly tags the runKind rather than claiming a headed desktop session.
const headless = (process.env.MUSTELEM_BENCHMARK_HEADLESS ?? process.env.MUSTELEM_BENCHMARK_HEADLESS) !== '0';

export default defineConfig({
  testDir: '.',
  testMatch: 'large-benchmark.spec.ts',
  timeout: 10 * 60_000,
  workers: 1,
  reporter: 'list',
  outputDir: 'test-results-linux-gpu',
  use: {
    baseURL: 'http://127.0.0.1:5193',
    headless,
    viewport: { width: 1920, height: 1080 },
    deviceScaleFactor: 1,
    launchOptions: {
      args: [
        '--use-gl=angle',
        '--use-angle=vulkan',
        '--enable-features=Vulkan',
        '--enable-webgl',
        '--ignore-gpu-blocklist',
        '--enable-precise-memory-info',
        '--js-flags=--expose-gc',
      ],
    },
  },
  webServer: [
    {
      command: 'dotnet src/Mustelem.Render.Server/bin/Release/net8.0/Mustelem.Render.Server.dll',
      cwd: prototypeRoot,
      url: 'http://127.0.0.1:5194/healthz',
      timeout: 120_000,
      reuseExistingServer: false,
      env: {
        ...process.env,
        DOTNET_ROLL_FORWARD: 'Major',
        ASPNETCORE_ENVIRONMENT: 'Development',
        MUSTELEM_RENDER_PORT: '5194',
        MUSTELEM_RENDER_ALLOWED_ORIGINS: 'http://127.0.0.1:5193',
        MUSTELEM_RENDER_SCENE: 'large',
        MUSTELEM_RENDER_CHUNK_CELL_ROWS: (process.env.MUSTELEM_RENDER_CHUNK_CELL_ROWS ?? process.env.MUSTELEM_RENDER_CHUNK_CELL_ROWS) ?? '50',
        MUSTELEM_RENDER_RESOURCE_CAP_BYTES: (process.env.MUSTELEM_RENDER_RESOURCE_CAP_BYTES ?? process.env.MUSTELEM_RENDER_RESOURCE_CAP_BYTES) ?? '8388608',
      },
    },
    {
      command: 'npx vite preview --host=127.0.0.1 --port=5193',
      cwd: clientRoot,
      url: 'http://127.0.0.1:5193',
      timeout: 120_000,
      reuseExistingServer: false,
    },
  ],
});
