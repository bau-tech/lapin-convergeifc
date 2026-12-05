#!/usr/bin/env node
// Links the lapin-pro checkout's interface libraries as ui/node_modules: LAPIN_PRO=<checkout> node setup.mjs
// (the checkout has had `pnpm install`).
import { existsSync, rmSync, symlinkSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const lapinPro = process.env.LAPIN_PRO ? resolve(process.env.LAPIN_PRO) : null;
if (!lapinPro) throw new Error('Give the lapin-pro checkout: LAPIN_PRO=<folder>');
const from = join(lapinPro, 'ui', 'node_modules');
if (!existsSync(from)) throw new Error(`${from} is not there: run pnpm install in the lapin-pro checkout first.`);
const link = join(here, 'ui', 'node_modules');
rmSync(link, { recursive: true, force: true });
symlinkSync(from, link, 'junction');
console.log(`ui/node_modules -> ${from}`);
