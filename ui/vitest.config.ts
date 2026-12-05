// Run with Lapin's own vitest, after setup.mjs: node node_modules/vitest/vitest.mjs run --root . (in ui/).
import { fileURLToPath } from 'node:url';

export default {
  resolve: { alias: { '@lapin/sdk': fileURLToPath(new URL('./test/sdk-stub.ts', import.meta.url)) } },
  test: { include: ['test/**/*.test.ts'], environment: 'node' },
};
